using Api.Tests.Support;
using Application.Abstractions.Services.Laboratories;
using Application.DTO.Laboratories;
using Domain.User.Enums;
using Infrastructure.Exceptions;
using Moq;
using Xunit;

namespace Api.Tests;

/// <summary>
/// Ведомость (CB-7, ТиППИ: выставление оценок и допуск): посещаемость проверяется до записи,
/// преподаватель меняет только своих студентов (решает SQL по переданному преподавателю), допуск уведомляет студента.
/// </summary>
public sealed class GradebookServiceTests
{
    private static readonly Guid Teacher = Guid.NewGuid();
    private static readonly Guid Student = Guid.NewGuid();

    private readonly LaboratoryServiceHarness _harness = new();

    [Theory]
    [InlineData(5, 4)]
    [InlineData(-1, 10)]
    [InlineData(0, -1)]
    public async Task Attendance_outside_the_lesson_count_is_rejected_before_the_gradebook_changes(int attended, int total)
    {
        var error = await Assert.ThrowsAsync<LaboratoryException>(() => _harness.Create(Teacher, UserRole.Teacher)
            .UpdateGradebookAsync(Student, new UpdateTeacherGradebookRequest { LessonsAttended = attended, TotalLessons = total },
                CancellationToken.None));

        Assert.Equal(ErrorCodes.GradebookAttendanceInvalid, error.Code);
        _harness.Repository.Verify(x => x.UpdateGradebookAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<UpdateTeacherGradebookRequest>(), It.IsAny<bool>(),
            It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty(_harness.Notifications);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(12, 12)]
    public async Task Boundary_attendance_is_accepted(int attended, int total)
    {
        var request = new UpdateTeacherGradebookRequest { LessonsAttended = attended, TotalLessons = total };
        _harness.Repository.Setup(x => x.UpdateGradebookAsync(Teacher, Student, request, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TeacherGradebookItemDto { StudentId = Student, LessonsAttended = attended, TotalLessons = total });

        var result = await _harness.Create(Teacher, UserRole.Teacher).UpdateGradebookAsync(Student, request, CancellationToken.None);

        Assert.Equal(attended, result.LessonsAttended);
        Assert.Empty(_harness.Notifications);
    }

    [Fact]
    public async Task Exam_admission_notifies_the_student()
    {
        var request = new UpdateTeacherGradebookRequest { LessonsAttended = 10, TotalLessons = 12, IsExamAllowed = true };
        _harness.Repository.Setup(x => x.UpdateGradebookAsync(Teacher, Student, request, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TeacherGradebookItemDto { StudentId = Student, IsExamAllowed = true });

        await _harness.Create(Teacher, UserRole.Teacher).UpdateGradebookAsync(Student, request, CancellationToken.None);

        var notification = Assert.Single(_harness.Notifications);
        Assert.Equal(Student, notification.UserId);
        Assert.Equal("Допуск к зачёту", notification.Title);
        Assert.Equal(Student, Assert.Single(_harness.Pushes).UserId);
    }

    [Theory]
    [InlineData(UserRole.Teacher, false)]
    [InlineData(UserRole.Admin, true)]
    [InlineData(UserRole.SuperAdmin, true)]
    public async Task Gradebook_reads_and_writes_are_scoped_by_role(UserRole role, bool expectedIncludeAll)
    {
        var user = Guid.NewGuid();
        var request = new UpdateTeacherGradebookRequest { LessonsAttended = 1, TotalLessons = 2 };
        _harness.Repository.Setup(x => x.UpdateGradebookAsync(user, Student, request, expectedIncludeAll, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TeacherGradebookItemDto { StudentId = Student });
        _harness.Repository.Setup(x => x.GetTeacherGradebookAsync(
                It.IsAny<GetTeacherGradebookRequest>(), user, expectedIncludeAll, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResultDto<TeacherGradebookItemDto>([], 0, 1, 20));
        var service = _harness.Create(user, role);

        await service.UpdateGradebookAsync(Student, request, CancellationToken.None);
        await service.GetTeacherGradebookAsync(new GetTeacherGradebookRequest(), CancellationToken.None);

        _harness.Repository.Verify(x => x.UpdateGradebookAsync(user, Student, request, expectedIncludeAll, It.IsAny<CancellationToken>()),
            Times.Once);
        _harness.Repository.Verify(x => x.GetTeacherGradebookAsync(
            It.IsAny<GetTeacherGradebookRequest>(), user, expectedIncludeAll, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Student_without_a_gradebook_row_gets_not_found()
    {
        _harness.Repository.Setup(x => x.GetMyGradebookAsync(Student, It.IsAny<CancellationToken>()))
            .ReturnsAsync((GetMyGradebookResponse?)null);

        var error = await Assert.ThrowsAsync<LaboratoryException>(() =>
            _harness.Create(Student, UserRole.Student).GetMyGradebookAsync(CancellationToken.None));

        Assert.Equal(ErrorCodes.GradebookNotFound, error.Code);
    }
}
