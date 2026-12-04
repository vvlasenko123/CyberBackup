using System.IO.Compression;
using System.Text;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Groups.Contracts;
using Application.Abstractions.Services.Laboratories;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.Abstractions.Services.Posts.Contracts;
using Application.DTO.Auth;
using Application.DTO.Laboratories;
using Domain.Laboratories.Enums;
using Domain.Repositories;
using Domain.User.Enums;
using Infrastructure.Exceptions;
using Moq;
using Xunit;

namespace Api.Tests;

/// <summary>
/// Загрузка отчёта: тип по содержимому, проверки состояния до записи в хранилище,
/// компенсирующее удаление объекта и безопасное имя файла.
/// </summary>
public sealed class ReportUploadSecurityTests
{
    private const string DocxMime = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    private static readonly Guid StudentId = Guid.NewGuid();
    private static readonly Guid LaboratoryId = Guid.NewGuid();

    private readonly Mock<ILaboratoryRepository> _repository = new();
    private readonly Mock<ILaboratoryReportFileStorage> _storage = new();
    private readonly LaboratoryService _service;
    private GetLaboratoryDetailsResponse _details = new() { Id = LaboratoryId, AllowReportUpload = true };
    private UploadLaboratoryReportFileDto? _saved;
    private long _positionAtSave = -1;

    public ReportUploadSecurityTests()
    {
        var jwt = new Mock<IJwtService>();
        jwt.Setup(x => x.GetCurrentUser()).Returns(new CurrentTokenUserDto(StudentId, UserRole.Student));
        _repository.Setup(x => x.GetStudentLaboratoryDetailsAsync(StudentId, LaboratoryId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _details);
        _repository.Setup(x => x.GetTeacherIdsForStudentAsync(StudentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Guid>());
        _repository.Setup(x => x.UploadReportAsync(StudentId, LaboratoryId, It.IsAny<SavedLaboratoryReportFileDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, Guid _, SavedLaboratoryReportFileDto file, CancellationToken _) =>
                new UploadLaboratoryReportResponse { FileName = file.OriginalFileName, FileSizeBytes = file.FileSizeBytes });
        _storage.Setup(x => x.SaveAsync(It.IsAny<UploadLaboratoryReportFileDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((UploadLaboratoryReportFileDto file, CancellationToken _) =>
            {
                _saved = file;
                _positionAtSave = file.Content.Position;
                return new SavedLaboratoryReportFileDto("laboratory-reports/object.pdf", file.FileName, file.ContentType, file.Length);
            });

        _service = new LaboratoryService(
            _repository.Object,
            _storage.Object,
            Mock.Of<ILaboratoryFlagHashService>(),
            jwt.Object,
            Mock.Of<INotificationPushService>(),
            Mock.Of<INotificationRepository>(),
            Mock.Of<IPostRepository>(),
            Mock.Of<IGroupRepository>(),
            Mock.Of<ILaboratoryFlagVerifier>(),
            Mock.Of<IFlagAttemptLimiter>(),
            Mock.Of<IPersonalFlagService>());
    }

    [Theory]
    [InlineData("report.pdf", "application/pdf")]
    [InlineData("report.docx", DocxMime)]
    public async Task Renamed_file_with_foreign_content_is_rejected_before_storage(string fileName, string contentType)
    {
        var error = await Assert.ThrowsAsync<LaboratoryException>(() =>
            Upload(fileName, contentType, Encoding.UTF8.GetBytes("<html><script>alert(1)</script></html>")));

        Assert.Equal(ErrorCodes.LaboratoryReportInvalidFileType, error.Code);
        _storage.Verify(x => x.SaveAsync(It.IsAny<UploadLaboratoryReportFileDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Pdf_renamed_to_docx_is_rejected()
    {
        var error = await Assert.ThrowsAsync<LaboratoryException>(() => Upload("report.docx", DocxMime, Pdf()));

        Assert.Equal(ErrorCodes.LaboratoryReportInvalidFileType, error.Code);
    }

    [Fact]
    public async Task Zip_without_word_document_is_not_accepted_as_docx()
    {
        var error = await Assert.ThrowsAsync<LaboratoryException>(() =>
            Upload("report.docx", DocxMime, Zip("[Content_Types].xml", "xl/workbook.xml")));

        Assert.Equal(ErrorCodes.LaboratoryReportInvalidFileType, error.Code);
    }

    [Fact]
    public async Task Legacy_doc_is_rejected_like_the_hint_says()
    {
        var error = await Assert.ThrowsAsync<LaboratoryException>(() => Upload("report.doc", "application/msword", Pdf()));

        Assert.Equal(ErrorCodes.LaboratoryReportInvalidFileType, error.Code);
    }

    [Theory]
    [InlineData("report.pdf", "application/octet-stream", "application/pdf")]
    [InlineData("Отчёт.DOCX", "", DocxMime)]
    public async Task Valid_content_is_stored_with_canonical_type(string fileName, string clientType, string storedType)
    {
        var bytes = fileName.EndsWith("pdf", StringComparison.OrdinalIgnoreCase) ? Pdf() : Zip("[Content_Types].xml", "word/document.xml");

        await Upload(fileName, clientType, bytes);

        Assert.NotNull(_saved);
        Assert.Equal(storedType, _saved!.ContentType);
        Assert.Equal(0, _positionAtSave);
    }

    [Theory]
    [InlineData(LaboratoryReportStatus.Submitted, ErrorCodes.LaboratoryReportPendingReview)]
    [InlineData(LaboratoryReportStatus.UnderReview, ErrorCodes.LaboratoryReportPendingReview)]
    [InlineData(LaboratoryReportStatus.Accepted, ErrorCodes.LaboratoryReportAcceptedFinal)]
    [InlineData(LaboratoryReportStatus.RevisionRequired, ErrorCodes.LaboratoryReportResubmitForbidden)]
    public async Task Report_state_is_checked_before_the_file_is_written(LaboratoryReportStatus status, string code)
    {
        _details = _details with { ReportStatus = status, AllowReportUpload = false };

        var error = await Assert.ThrowsAsync<LaboratoryException>(() => Upload("report.pdf", "application/pdf", Pdf()));

        Assert.Equal(code, error.Code);
        _storage.Verify(x => x.SaveAsync(It.IsAny<UploadLaboratoryReportFileDto>(), It.IsAny<CancellationToken>()), Times.Never);
        _repository.Verify(x => x.UploadReportAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<SavedLaboratoryReportFileDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Failed_metadata_write_removes_the_stored_object_and_keeps_the_original_error()
    {
        _repository.Setup(x => x.UploadReportAsync(StudentId, LaboratoryId, It.IsAny<SavedLaboratoryReportFileDto>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new LaboratoryException(ErrorCodes.LaboratoryReportPendingReview, "Предыдущая версия отчета ожидает проверки"));
        _storage.Setup(x => x.DeleteAsync("laboratory-reports/object.pdf", CancellationToken.None))
            .ThrowsAsync(new IOException("minio is down"));

        var error = await Assert.ThrowsAsync<LaboratoryException>(() => Upload("report.pdf", "application/pdf", Pdf()));

        Assert.Equal(ErrorCodes.LaboratoryReportPendingReview, error.Code);
        _storage.Verify(x => x.DeleteAsync("laboratory-reports/object.pdf", CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task Successful_upload_does_not_remove_the_object()
    {
        await Upload("report.pdf", "application/pdf", Pdf());

        _storage.Verify(x => x.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("..\\..\\secret\\report.pdf", "report.pdf")]
    [InlineData("../../etc/report.pdf", "report.pdf")]
    [InlineData("отчёт‮fdp.exe.pdf", "отчётfdp.exe.pdf")]
    [InlineData("line\r\nbreak\t.pdf", "linebreak.pdf")]
    [InlineData("   .pdf", "file.pdf")]
    public async Task Stored_file_name_is_sanitized(string fileName, string expected)
    {
        await Upload(fileName, "application/pdf", Pdf());

        Assert.Equal(expected, _saved!.FileName);
    }

    [Fact]
    public async Task Overlong_file_name_is_shortened_keeping_the_extension()
    {
        await Upload(new string('a', 400) + ".pdf", "application/pdf", Pdf());

        Assert.True(_saved!.FileName.Length <= 255);
        Assert.EndsWith(".pdf", _saved.FileName);
    }

    private Task<UploadLaboratoryReportResponse> Upload(string fileName, string contentType, byte[] bytes)
        => _service.UploadReportAsync(
            LaboratoryId,
            new UploadLaboratoryReportFileDto(new MemoryStream(bytes), fileName, contentType, bytes.LongLength),
            CancellationToken.None);

    private static byte[] Pdf() => Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<<>>\nendobj\n%%EOF");

    internal static byte[] Zip(params string[] entries)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
                writer.Write("<x/>");
            }
        }

        return buffer.ToArray();
    }
}
