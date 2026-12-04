using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Questions;
using Application.Abstractions.Services.Questions.Contracts;
using Application.DTO.Auth;
using Application.DTO.Calendar;
using Application.DTO.Questions;
using Domain.Calendar;
using Domain.Repositories;
using Domain.User.Enums;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Api.Tests;

/// <summary>
/// Уведомления получателям сохраняются одной пачкой (EXTRA-PERF): число запросов к БД не растёт с числом
/// получателей, push уходит каждому с идентификатором сохранённого уведомления
/// </summary>
public sealed class NotificationBatchTests
{
    private readonly Mock<INotificationRepository> _notifications = new(MockBehavior.Strict);
    private readonly Mock<INotificationPushService> _push = new();
    private readonly List<IReadOnlyCollection<NotificationModel>> _batches = [];
    private readonly List<(Guid UserId, NotificationMessageDto Message)> _pushed = [];

    public NotificationBatchTests()
    {
        _notifications.Setup(x => x.CreateManyAsync(It.IsAny<IReadOnlyCollection<NotificationModel>>(),
                It.IsAny<CancellationToken>()))
            .Callback((IReadOnlyCollection<NotificationModel> batch, CancellationToken _) => _batches.Add(batch))
            .Returns(Task.CompletedTask);
        _push.Setup(x => x.SendToUserAsync(It.IsAny<Guid>(), It.IsAny<NotificationMessageDto>(), It.IsAny<CancellationToken>()))
            .Callback((Guid user, NotificationMessageDto message, CancellationToken _) => _pushed.Add((user, message)))
            .Returns(Task.CompletedTask);
    }

    [Fact]
    public async Task New_question_stores_one_batch_for_every_teacher_of_the_student()
    {
        var student = Guid.NewGuid();
        var teachers = Enumerable.Range(0, 40).Select(_ => Guid.NewGuid()).ToList();
        var questions = new Mock<IQuestionRepository>();
        questions.Setup(x => x.CreateQuestionAsync(student, It.IsAny<CreateQuestionRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreatedQuestionDto(Guid.NewGuid(), null));
        questions.Setup(x => x.GetTeacherIdsForStudentAsync(student, It.IsAny<CancellationToken>())).ReturnsAsync(teachers);
        var jwt = new Mock<IJwtService>();
        jwt.Setup(x => x.GetCurrentUser()).Returns(new CurrentTokenUserDto(student, UserRole.Student));
        var service = new QuestionService(questions.Object, Mock.Of<IQuestionAttachmentStorage>(),
            NullLogger<QuestionService>.Instance, jwt.Object, _push.Object, _notifications.Object);

        await service.CreateQuestionAsync(new CreateQuestionRequest { Description = "Не запускается стенд" }, default);

        var batch = Assert.Single(_batches);
        Assert.Equal(teachers, batch.Select(x => x.UserId));
        Assert.All(batch, x => Assert.False(x.IsRead));
        Assert.Equal(batch.Select(x => (x.UserId, x.Id)), _pushed.Select(x => (x.UserId, x.Message.Id)));
        _notifications.Verify(x => x.CreateAsync(It.IsAny<NotificationModel>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Question_about_a_work_the_student_cannot_see_is_not_found_and_notifies_nobody()
    {
        var student = Guid.NewGuid();
        var questions = new Mock<IQuestionRepository>();
        questions.Setup(x => x.CreateQuestionAsync(student, It.IsAny<CreateQuestionRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((CreatedQuestionDto?)null);
        var jwt = new Mock<IJwtService>();
        jwt.Setup(x => x.GetCurrentUser()).Returns(new CurrentTokenUserDto(student, UserRole.Student));
        var service = new QuestionService(questions.Object, Mock.Of<IQuestionAttachmentStorage>(),
            NullLogger<QuestionService>.Instance, jwt.Object, _push.Object, _notifications.Object);

        var error = await Assert.ThrowsAsync<Application.Abstractions.Services.Laboratories.LaboratoryException>(() =>
            service.CreateQuestionAsync(new CreateQuestionRequest { LaboratoryId = Guid.NewGuid(), Description = "Вопрос" }, default));

        Assert.Equal(Infrastructure.Exceptions.ErrorCodes.LaboratoryNotFound, error.Code);
        questions.Verify(x => x.GetTeacherIdsForStudentAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty(_batches);
    }

    [Fact]
    public async Task Student_without_teachers_makes_no_notification_query()
    {
        var student = Guid.NewGuid();
        var questions = new Mock<IQuestionRepository>();
        questions.Setup(x => x.CreateQuestionAsync(student, It.IsAny<CreateQuestionRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CreatedQuestionDto(Guid.NewGuid(), null));
        questions.Setup(x => x.GetTeacherIdsForStudentAsync(student, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var jwt = new Mock<IJwtService>();
        jwt.Setup(x => x.GetCurrentUser()).Returns(new CurrentTokenUserDto(student, UserRole.Student));
        var service = new QuestionService(questions.Object, Mock.Of<IQuestionAttachmentStorage>(),
            NullLogger<QuestionService>.Instance, jwt.Object, _push.Object, _notifications.Object);

        await service.CreateQuestionAsync(new CreateQuestionRequest { Description = "Вопрос" }, default);

        Assert.Empty(_batches);
        Assert.Empty(_pushed);
    }

    [Fact]
    public async Task Admin_event_stores_one_batch_for_all_recipients_except_the_creator()
    {
        var admin = Guid.NewGuid();
        var recipients = Enumerable.Range(0, 500).Select(_ => Guid.NewGuid()).Append(admin).ToList();
        var service = CalendarService(recipients);

        var created = await service.Create(Event(), admin, UserRole.Admin, default);

        var batch = Assert.Single(_batches);
        Assert.Equal(500, batch.Count);
        Assert.DoesNotContain(batch, x => x.UserId == admin);
        Assert.All(batch, x => Assert.Equal(created.Id, x.CalendarEventId));
        Assert.Equal(batch.Select(x => (x.UserId, x.Id)), _pushed.Select(x => (x.UserId, x.Message.Id)));
    }

    [Fact]
    public async Task Failed_batch_keeps_the_event_and_sends_no_push()
    {
        _notifications.Setup(x => x.CreateManyAsync(It.IsAny<IReadOnlyCollection<NotificationModel>>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db down"));
        var service = CalendarService([Guid.NewGuid(), Guid.NewGuid()]);

        var created = await service.Create(Event(), Guid.NewGuid(), UserRole.Admin, default);

        Assert.NotEqual(Guid.Empty, created.Id);
        Assert.Empty(_pushed);
    }

    private CalendarEventService CalendarService(IReadOnlyCollection<Guid> recipients)
    {
        var users = new Mock<IUserRepository>();
        users.Setup(x => x.GetUserIdsByRolesAsync(It.IsAny<IEnumerable<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(recipients);
        return new CalendarEventService(Mock.Of<ICalendarEventRepository>(), users.Object, _notifications.Object,
            _push.Object, NullLogger<CalendarEventService>.Instance);
    }

    private static CalendarEventDto Event() => new()
    {
        Title = "Защита лабораторных",
        StartsAtUtc = DateTimeOffset.UtcNow.AddDays(1),
        EndsAtUtc = DateTimeOffset.UtcNow.AddDays(1).AddHours(2)
    };
}
