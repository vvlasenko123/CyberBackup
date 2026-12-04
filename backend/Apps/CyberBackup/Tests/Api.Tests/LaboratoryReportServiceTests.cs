using System.Text;
using Api.Tests.Support;
using Application.Abstractions.Services.Laboratories;
using Application.DTO.Laboratories;
using Domain.Laboratories.Enums;
using Domain.User.Enums;
using Infrastructure.Exceptions;
using Moq;
using Xunit;

namespace Api.Tests;

/// <summary>
/// Сдача и проверка отчёта (CB-7, ТиППИ: отправка и проверка отчётов, выставление оценок).
/// Сервис должен отказывать до записи файла и до изменения отчёта, а после успешного шага — уведомлять нужных людей.
/// </summary>
public sealed class LaboratoryReportServiceTests
{
    private static readonly Guid Student = Guid.NewGuid();
    private static readonly Guid Teacher = Guid.NewGuid();
    private static readonly Guid Lab = Guid.NewGuid();
    private static readonly Guid Report = Guid.NewGuid();

    // Настоящая сигнатура PDF: проверка типа по содержимому (CB-16) должна пропускать такой файл
    private static readonly byte[] PdfBytes = Encoding.ASCII.GetBytes(
        "%PDF-1.7\n1 0 obj\n<< /Type /Catalog >>\nendobj\ntrailer\n<< /Root 1 0 R >>\n%%EOF\n");

    private const string PdfContentType = "application/pdf";

    private readonly LaboratoryServiceHarness _harness = new();

    [Fact]
    public async Task Upload_saves_the_file_records_the_version_for_the_current_student_and_notifies_their_teachers()
    {
        var otherTeacher = Guid.NewGuid();
        StudentLab(new GetLaboratoryDetailsResponse { Id = Lab, AllowReportUpload = true, ReportStatus = LaboratoryReportStatus.NotSubmitted });
        _harness.Storage.Setup(x => x.SaveAsync(It.IsAny<UploadLaboratoryReportFileDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SavedLaboratoryReportFileDto("laboratory-reports/1.pdf", "report.pdf", PdfContentType, PdfBytes.Length));
        _harness.Repository.Setup(x => x.UploadReportAsync(Student, Lab, It.IsAny<SavedLaboratoryReportFileDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UploadLaboratoryReportResponse());
        _harness.Repository.Setup(x => x.GetLaboratoryTitleAsync(Lab, It.IsAny<CancellationToken>())).ReturnsAsync("SQL-инъекции");
        _harness.Repository.Setup(x => x.GetTeacherIdsForStudentAsync(Student, It.IsAny<CancellationToken>()))
            .ReturnsAsync([Teacher, otherTeacher]);

        await StudentService().UploadReportAsync(Lab, Pdf("report.pdf"), CancellationToken.None);

        _harness.Storage.Verify(x => x.SaveAsync(
            It.Is<UploadLaboratoryReportFileDto>(file => file.FileName == "report.pdf" && file.Length == PdfBytes.Length),
            It.IsAny<CancellationToken>()), Times.Once);
        _harness.Repository.Verify(x => x.UploadReportAsync(
            Student, Lab, It.Is<SavedLaboratoryReportFileDto>(file => file.StoragePath == "laboratory-reports/1.pdf"),
            It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(new[] { Teacher, otherTeacher }, _harness.Notifications.Select(x => x.UserId));
        Assert.All(_harness.Notifications, x => Assert.Contains("«SQL-инъекции»", x.Message));
        Assert.Equal(new[] { Teacher, otherTeacher }, _harness.Pushes.Select(x => x.UserId));
    }

    [Fact]
    public async Task Upload_to_a_laboratory_the_student_cannot_see_is_not_found_and_stores_nothing()
    {
        StudentLab(null);

        var error = await Assert.ThrowsAsync<LaboratoryException>(() =>
            StudentService().UploadReportAsync(Lab, Pdf("report.pdf"), CancellationToken.None));

        Assert.Equal(ErrorCodes.LaboratoryNotFound, error.Code);
        AssertNothingStored();
    }

    [Fact]
    public async Task Upload_after_the_deadline_is_refused_before_the_file_is_stored()
    {
        StudentLab(new GetLaboratoryDetailsResponse
        {
            Id = Lab,
            AllowReportUpload = true,
            DeadlineAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1)
        });

        var error = await Assert.ThrowsAsync<LaboratoryException>(() =>
            StudentService().UploadReportAsync(Lab, Pdf("report.pdf"), CancellationToken.None));

        Assert.Equal(ErrorCodes.LaboratoryReportDeadlineExpired, error.Code);
        AssertNothingStored();
    }

    [Theory]
    [InlineData(0, "report.pdf", ErrorCodes.LaboratoryReportFileRequired)]
    [InlineData(10 * 1024 * 1024 + 1, "report.pdf", ErrorCodes.LaboratoryReportFileTooLarge)]
    [InlineData(64, "report.exe", ErrorCodes.LaboratoryReportInvalidFileType)]
    [InlineData(64, "report.pdf.html", ErrorCodes.LaboratoryReportInvalidFileType)]
    [InlineData(64, "report", ErrorCodes.LaboratoryReportInvalidFileType)]
    public async Task Upload_rejects_an_empty_oversized_or_foreign_type_file_and_releases_the_stream(
        long declaredLength,
        string fileName,
        string expectedCode)
    {
        StudentLab(new GetLaboratoryDetailsResponse { Id = Lab, AllowReportUpload = true });
        var content = new TrackingStream(PdfBytes);

        var error = await Assert.ThrowsAsync<LaboratoryException>(() => StudentService().UploadReportAsync(
            Lab,
            new UploadLaboratoryReportFileDto(content, fileName, PdfContentType, declaredLength),
            CancellationToken.None));

        Assert.Equal(expectedCode, error.Code);
        Assert.True(content.Disposed, "поток запроса должен закрываться и при отказе");
        AssertNothingStored();
    }

    [Theory]
    [InlineData(LaboratoryReportStatus.Accepted, 7, "Отчёт принят", "Получено 7 баллов")]
    [InlineData(LaboratoryReportStatus.RevisionRequired, null, "Нужны правки", "на доработку")]
    [InlineData(LaboratoryReportStatus.UnderReview, null, "Отчёт на проверке", "взят на проверку")]
    public async Task Review_by_the_teacher_is_scoped_to_them_and_notifies_the_student_about_the_outcome(
        LaboratoryReportStatus status,
        int? points,
        string expectedTitle,
        string expectedMessagePart)
    {
        var request = new ReviewLaboratoryReportRequest { Status = status, Points = points, Comment = "Добавьте вывод" };
        _harness.Repository.Setup(x => x.ReviewReportAsync(Teacher, false, Report, request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ReviewLaboratoryReportResponse
            {
                ReportId = Report,
                StudentId = Student,
                Status = status,
                Points = points,
                LaboratoryTitle = "XSS"
            });

        var result = await _harness.Create(Teacher, UserRole.Teacher).ReviewReportAsync(Report, request, CancellationToken.None);

        Assert.Equal(status, result.Status);
        var notification = Assert.Single(_harness.Notifications);
        Assert.Equal(Student, notification.UserId);
        Assert.Equal(expectedTitle, notification.Title);
        Assert.Contains("«XSS»", notification.Message);
        Assert.Contains(expectedMessagePart, notification.Message);
        Assert.Equal(Student, Assert.Single(_harness.Pushes).UserId);
    }

    [Theory]
    [InlineData(UserRole.Admin)]
    [InlineData(UserRole.SuperAdmin)]
    public async Task Review_by_an_administrator_is_not_limited_to_own_laboratories(UserRole role)
    {
        var admin = Guid.NewGuid();
        var request = new ReviewLaboratoryReportRequest { Status = LaboratoryReportStatus.Accepted, Points = 10 };
        _harness.Repository.Setup(x => x.ReviewReportAsync(admin, true, Report, request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ReviewLaboratoryReportResponse { ReportId = Report, StudentId = Student, Points = 10 });

        await _harness.Create(admin, role).ReviewReportAsync(Report, request, CancellationToken.None);

        _harness.Repository.Verify(x => x.ReviewReportAsync(admin, true, Report, request, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Review_without_a_student_in_the_result_sends_no_notification()
    {
        var request = new ReviewLaboratoryReportRequest { Status = LaboratoryReportStatus.UnderReview };
        _harness.Repository.Setup(x => x.ReviewReportAsync(Teacher, false, Report, request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ReviewLaboratoryReportResponse { ReportId = Report, StudentId = Guid.Empty });

        await _harness.Create(Teacher, UserRole.Teacher).ReviewReportAsync(Report, request, CancellationToken.None);

        Assert.Empty(_harness.Notifications);
        Assert.Empty(_harness.Pushes);
    }

    private const string TooLongComment = "4001";

    [Theory]
    [InlineData(LaboratoryReportStatus.Submitted, 5, null, ErrorCodes.LaboratoryReviewInvalidStatus)]
    [InlineData(LaboratoryReportStatus.NotSubmitted, null, null, ErrorCodes.LaboratoryReviewInvalidStatus)]
    [InlineData((LaboratoryReportStatus)99, null, null, ErrorCodes.LaboratoryReviewInvalidStatus)]
    [InlineData(LaboratoryReportStatus.Accepted, null, null, ErrorCodes.LaboratoryReviewPointsRequired)]
    [InlineData(LaboratoryReportStatus.Accepted, -1, null, ErrorCodes.LaboratoryReviewPointsOutOfRange)]
    [InlineData(LaboratoryReportStatus.RevisionRequired, null, "   ", ErrorCodes.LaboratoryReviewCommentRequired)]
    [InlineData(LaboratoryReportStatus.RevisionRequired, null, TooLongComment, ErrorCodes.LaboratoryReviewCommentTooLong)]
    public async Task Review_with_an_invalid_outcome_is_rejected_before_the_report_changes(
        LaboratoryReportStatus status,
        int? points,
        string? comment,
        string expectedCode)
    {
        var error = await Assert.ThrowsAsync<LaboratoryException>(() =>
            _harness.Create(Teacher, UserRole.Teacher).ReviewReportAsync(Report, new ReviewLaboratoryReportRequest
            {
                Status = status,
                Points = points,
                Comment = comment == TooLongComment ? new string('a', 4001) : comment
            }, CancellationToken.None));

        Assert.Equal(expectedCode, error.Code);
        _harness.Repository.Verify(x => x.ReviewReportAsync(
            It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<Guid>(), It.IsAny<ReviewLaboratoryReportRequest>(),
            It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty(_harness.Notifications);
    }

    [Fact]
    public async Task Accepting_with_zero_points_and_a_4000_character_comment_is_allowed()
    {
        var request = new ReviewLaboratoryReportRequest
        {
            Status = LaboratoryReportStatus.Accepted,
            Points = 0,
            Comment = new string('a', 4000)
        };
        _harness.Repository.Setup(x => x.ReviewReportAsync(Teacher, false, Report, request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ReviewLaboratoryReportResponse { ReportId = Report, StudentId = Student, Points = 0 });

        var result = await _harness.Create(Teacher, UserRole.Teacher).ReviewReportAsync(Report, request, CancellationToken.None);

        Assert.Equal(0, result.Points);
    }

    [Fact]
    public async Task Teacher_report_card_of_someone_else_is_not_found()
    {
        _harness.Repository.Setup(x => x.GetTeacherReportDetailsAsync(Report, Teacher, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync((GetTeacherReportDetailsResponse?)null);

        var error = await Assert.ThrowsAsync<LaboratoryException>(() =>
            _harness.Create(Teacher, UserRole.Teacher).GetTeacherReportDetailsAsync(Report, CancellationToken.None));

        Assert.Equal(ErrorCodes.LaboratoryReportNotFound, error.Code);
    }

    [Fact]
    public async Task Teacher_report_file_is_requested_with_ownership_and_missing_versions_are_not_found()
    {
        var version = Guid.NewGuid();
        _harness.Repository.Setup(x => x.GetReportFileAsync(Report, version, Teacher, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync((LaboratoryReportFileDto?)null);

        var error = await Assert.ThrowsAsync<LaboratoryException>(() =>
            _harness.Create(Teacher, UserRole.Teacher).GetReportFileAsync(Report, version, CancellationToken.None));

        Assert.Equal(ErrorCodes.LaboratoryReportVersionNotFound, error.Code);
    }

    [Fact]
    public async Task Student_report_and_its_files_require_access_to_the_laboratory()
    {
        _harness.Repository.Setup(x => x.CanAccessLaboratoryAsync(Student, Lab, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var service = StudentService();

        var report = await Assert.ThrowsAsync<LaboratoryException>(() => service.GetMyReportAsync(Lab, CancellationToken.None));
        var file = await Assert.ThrowsAsync<LaboratoryException>(() =>
            service.GetStudentReportFileAsync(Lab, Guid.NewGuid(), CancellationToken.None));

        Assert.Equal(ErrorCodes.LaboratoryNotFound, report.Code);
        Assert.Equal(ErrorCodes.LaboratoryNotFound, file.Code);
        _harness.Repository.Verify(x => x.GetMyReportAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _harness.Repository.Verify(x => x.GetStudentReportFileAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Student_without_a_submitted_report_gets_report_not_found()
    {
        _harness.Repository.Setup(x => x.CanAccessLaboratoryAsync(Student, Lab, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _harness.Repository.Setup(x => x.GetMyReportAsync(Student, Lab, It.IsAny<CancellationToken>()))
            .ReturnsAsync((GetMyLaboratoryReportResponse?)null);

        var error = await Assert.ThrowsAsync<LaboratoryException>(() => StudentService().GetMyReportAsync(Lab, CancellationToken.None));

        Assert.Equal(ErrorCodes.LaboratoryReportNotFound, error.Code);
    }

    private LaboratoryService StudentService() => _harness.Create(Student, UserRole.Student);

    private void StudentLab(GetLaboratoryDetailsResponse? details) =>
        _harness.Repository.Setup(x => x.GetStudentLaboratoryDetailsAsync(Student, Lab, It.IsAny<CancellationToken>()))
            .ReturnsAsync(details);

    private static UploadLaboratoryReportFileDto Pdf(string fileName) =>
        new(new MemoryStream(PdfBytes), fileName, PdfContentType, PdfBytes.Length);

    private void AssertNothingStored()
    {
        _harness.Storage.Verify(x => x.SaveAsync(It.IsAny<UploadLaboratoryReportFileDto>(), It.IsAny<CancellationToken>()), Times.Never);
        _harness.Repository.Verify(x => x.UploadReportAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<SavedLaboratoryReportFileDto>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty(_harness.Notifications);
    }

    private sealed class TrackingStream(byte[] bytes) : MemoryStream(bytes)
    {
        internal bool Disposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }

        public override ValueTask DisposeAsync()
        {
            Disposed = true;
            return base.DisposeAsync();
        }
    }
}
