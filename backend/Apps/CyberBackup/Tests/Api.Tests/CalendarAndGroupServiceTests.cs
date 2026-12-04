using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Groups;
using Application.Abstractions.Services.Groups.Contracts;
using Application.Abstractions.UseCases.Calendar;
using Application.DTO.Auth;
using Application.DTO.Calendar;
using Application.DTO.Groups;
using Domain.Calendar;
using Domain.Calendar.Enums;
using Domain.Repositories;
using Domain.User.Enums;
using Infrastructure.Exceptions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Api.Tests;

/// <summary>
/// Календарь и группы (CB-7): кто получает уведомление о событии, кто какие события видит и удаляет,
/// проверка дат и названий до записи.
/// </summary>
public sealed class CalendarAndGroupServiceTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 10, 7, 0, 0, TimeSpan.Zero);

    private readonly Mock<ICalendarEventRepository> _events = new();
    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<INotificationRepository> _notifications = new();
    private readonly Mock<INotificationPushService> _push = new();
    private readonly List<NotificationModel> _sent = [];

    public CalendarAndGroupServiceTests()
    {
        _notifications.Setup(x => x.CreateAsync(It.IsAny<NotificationModel>(), It.IsAny<CancellationToken>()))
            .Callback((NotificationModel notification, CancellationToken _) => _sent.Add(notification))
            .Returns(Task.CompletedTask);
        // Уведомления о событии сохраняются одной пачкой (EXTRA-PERF)
        _notifications.Setup(x => x.CreateManyAsync(It.IsAny<IReadOnlyCollection<NotificationModel>>(), It.IsAny<CancellationToken>()))
            .Callback((IReadOnlyCollection<NotificationModel> batch, CancellationToken _) => _sent.AddRange(batch))
            .Returns(Task.CompletedTask);
    }

    [Fact]
    public async Task Teacher_event_notifies_their_students_and_the_administrators_but_not_the_teacher()
    {
        var teacher = Guid.NewGuid();
        var student = Guid.NewGuid();
        var admin = Guid.NewGuid();
        _users.Setup(x => x.GetStudentIdsByTeacherAsync(teacher, It.IsAny<CancellationToken>())).ReturnsAsync([student, teacher]);
        _users.Setup(x => x.GetUserIdsByRolesAsync(
                It.Is<IEnumerable<int>>(roles => roles.SequenceEqual(new[] { (int)UserRole.Admin, (int)UserRole.SuperAdmin })),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([admin, student]);

        var created = await Calendar().Create(Event(" Защита работ "), teacher, UserRole.Teacher, CancellationToken.None);

        Assert.Equal("Защита работ", created.Title);
        Assert.Equal(teacher, created.UserId);
        Assert.Equal(CalendarEventStatus.Active, created.Status);
        _events.Verify(x => x.CreateAsync(created, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(new[] { student, admin }, _sent.Select(x => x.UserId));
        Assert.All(_sent, x => Assert.Equal(created.Id, x.CalendarEventId));
        // Время в тексте — в часовом поясе занятий, по умолчанию Екатеринбург (UTC+5), L-19
        Assert.All(_sent, x => Assert.Equal("Защита работ — 10.12.2026 12:00", x.Message));
    }

    [Fact]
    public async Task Administrator_event_notifies_students_and_teachers()
    {
        var admin = Guid.NewGuid();
        var recipients = new[] { Guid.NewGuid(), Guid.NewGuid() };
        _users.Setup(x => x.GetUserIdsByRolesAsync(
                It.Is<IEnumerable<int>>(roles => roles.SequenceEqual(new[] { (int)UserRole.Student, (int)UserRole.Teacher })),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(recipients);

        await Calendar().Create(Event("Зачёт"), admin, UserRole.SuperAdmin, CancellationToken.None);

        Assert.Equal(recipients, _sent.Select(x => x.UserId));
    }

    [Fact]
    public async Task Student_event_sends_no_notifications()
    {
        await Calendar().Create(Event("Своё"), Guid.NewGuid(), UserRole.Student, CancellationToken.None);

        Assert.Empty(_sent);
        _users.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Failed_notification_does_not_cancel_the_event_or_the_other_recipients()
    {
        var admin = Guid.NewGuid();
        var broken = Guid.NewGuid();
        var ok = Guid.NewGuid();
        _users.Setup(x => x.GetUserIdsByRolesAsync(It.IsAny<IEnumerable<int>>(), It.IsAny<CancellationToken>())).ReturnsAsync([broken, ok]);
        _push.Setup(x => x.SendToUserAsync(broken, It.IsAny<NotificationMessageDto>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("hub down"));

        var created = await Calendar().Create(Event("Вебинар"), admin, UserRole.Admin, CancellationToken.None);

        Assert.NotEqual(Guid.Empty, created.Id);
        _push.Verify(x => x.SendToUserAsync(ok, It.IsAny<NotificationMessageDto>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Failed_recipient_lookup_is_logged_and_the_event_is_still_created()
    {
        _users.Setup(x => x.GetUserIdsByRolesAsync(It.IsAny<IEnumerable<int>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException());

        var created = await Calendar().Create(Event("Лекция"), Guid.NewGuid(), UserRole.Admin, CancellationToken.None);

        _events.Verify(x => x.CreateAsync(created, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Empty(_sent);
    }

    [Theory]
    [InlineData("  ", 60, null, ErrorCodes.CalendarTitleRequired)]
    [InlineData("long", 60, null, ErrorCodes.CalendarTitleTooLong)]
    [InlineData("Лекция", 0, null, ErrorCodes.CalendarInvalidDates)]
    [InlineData("Лекция", -30, null, ErrorCodes.CalendarInvalidDates)]
    [InlineData("Лекция", 60, 5, ErrorCodes.CalendarInvalidNotificationDate)]
    public async Task Invalid_event_is_rejected_before_it_is_stored(
        string title,
        int durationMinutes,
        int? notifyMinutesAfterStart,
        string expectedCode)
    {
        var request = new CalendarEventDto
        {
            Title = title == "long" ? new string('t', 256) : title,
            StartsAtUtc = Start,
            EndsAtUtc = Start.AddMinutes(durationMinutes),
            NotifyAtUtc = notifyMinutesAfterStart is { } minutes ? Start.AddMinutes(minutes) : null
        };

        var error = await Assert.ThrowsAsync<BusinessException>(() =>
            Calendar().Create(request, Guid.NewGuid(), UserRole.Teacher, CancellationToken.None));

        Assert.Equal(expectedCode, error.Code);
        _events.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Administrator_deletes_any_event_and_teacher_only_their_own()
    {
        var id = Guid.NewGuid();
        var teacher = Guid.NewGuid();

        await Calendar().DeleteAsync(id, Guid.NewGuid(), isAdmin: true, CancellationToken.None);
        await Calendar().DeleteAsync(id, teacher, isAdmin: false, CancellationToken.None);

        _events.Verify(x => x.DeleteByIdAsync(id, It.IsAny<CancellationToken>()), Times.Once);
        _events.Verify(x => x.DeleteAsync(id, teacher, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(UserRole.Student, "student")]
    [InlineData(UserRole.Teacher, "teacher")]
    [InlineData(UserRole.Admin, "all")]
    [InlineData(UserRole.SuperAdmin, "all")]
    public async Task Each_role_reads_its_own_calendar_scope(UserRole role, string expectedScope)
    {
        var user = Guid.NewGuid();
        _events.Setup(x => x.GetStudentEventsAsync(user, null, It.IsAny<CancellationToken>())).ReturnsAsync([Model("student")]);
        _events.Setup(x => x.GetTeacherEventsAsync(user, null, It.IsAny<CancellationToken>())).ReturnsAsync([Model("teacher")]);
        _events.Setup(x => x.GetAllAsync(null, It.IsAny<CancellationToken>())).ReturnsAsync([Model("all")]);
        var useCase = new GetCalendarEventsUseCaseManager(Calendar(), new FixedJwt(user, role));

        var events = await useCase.Execute(null, CancellationToken.None);

        Assert.Equal(expectedScope, Assert.Single(events).Title);
    }

    [Fact]
    public async Task Create_use_case_passes_the_current_user_and_role()
    {
        var teacher = Guid.NewGuid();
        _users.Setup(x => x.GetStudentIdsByTeacherAsync(teacher, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _users.Setup(x => x.GetUserIdsByRolesAsync(It.IsAny<IEnumerable<int>>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var useCase = new CreateCalendarEventUseCaseManager(Calendar(), new FixedJwt(teacher, UserRole.Teacher));

        var created = await useCase.Execute(Event("Практика"), CancellationToken.None);

        Assert.Equal(teacher, created.UserId);
        _users.Verify(x => x.GetStudentIdsByTeacherAsync(teacher, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("  ", ErrorCodes.GroupNameRequired)]
    [InlineData("", ErrorCodes.GroupNameRequired)]
    [InlineData("long", ErrorCodes.GroupNameTooLong)]
    public async Task Group_name_is_validated_on_create_and_rename(string name, string expectedCode)
    {
        var repository = new Mock<IGroupRepository>();
        var service = new GroupService(repository.Object);
        var value = name == "long" ? new string('g', 256) : name;

        var create = await Assert.ThrowsAsync<GroupException>(() =>
            service.CreateGroupAsync(new CreateGroupRequest { Name = value }, CancellationToken.None));
        var rename = await Assert.ThrowsAsync<GroupException>(() =>
            service.RenameGroupAsync(Guid.NewGuid(), value, CancellationToken.None));

        Assert.Equal(expectedCode, create.Code);
        Assert.Equal(expectedCode, rename.Code);
        repository.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Group_name_is_trimmed_and_255_characters_are_allowed()
    {
        var repository = new Mock<IGroupRepository>();
        var service = new GroupService(repository.Object);
        var group = Guid.NewGuid();
        var longest = new string('g', 255);

        await service.CreateGroupAsync(new CreateGroupRequest { Name = "  ИБ-21  " }, CancellationToken.None);
        await service.RenameGroupAsync(group, $" {longest} ", CancellationToken.None);

        repository.Verify(x => x.CreateGroupAsync("ИБ-21", It.IsAny<CancellationToken>()), Times.Once);
        repository.Verify(x => x.RenameGroupAsync(group, longest, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Missing_group_is_not_found()
    {
        var repository = new Mock<IGroupRepository>();
        repository.Setup(x => x.GetGroupDetailsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((GetGroupDetailsResponse?)null);

        var error = await Assert.ThrowsAsync<GroupException>(() =>
            new GroupService(repository.Object).GetGroupDetailsAsync(Guid.NewGuid(), CancellationToken.None));

        Assert.Equal(ErrorCodes.GroupNotFound, error.Code);
    }

    [Fact]
    public async Task Group_membership_changes_reach_the_repository_unchanged()
    {
        var repository = new Mock<IGroupRepository>();
        var service = new GroupService(repository.Object);
        var group = Guid.NewGuid();
        var user = Guid.NewGuid();
        Guid[] users = [user, Guid.NewGuid()];

        await service.AddStudentToGroupAsync(group, user, CancellationToken.None);
        await service.AddStudentsToGroupAsync(group, users, CancellationToken.None);
        await service.RemoveStudentFromGroupAsync(group, user, CancellationToken.None);
        await service.AddTeacherToGroupAsync(group, user, CancellationToken.None);
        await service.AddTeachersToGroupAsync(group, users, CancellationToken.None);
        await service.RemoveTeacherFromGroupAsync(group, user, CancellationToken.None);
        await service.DeleteGroupAsync(group, CancellationToken.None);

        repository.Verify(x => x.AddStudentToGroupAsync(group, user, It.IsAny<CancellationToken>()), Times.Once);
        repository.Verify(x => x.AddStudentsToGroupAsync(group, users, It.IsAny<CancellationToken>()), Times.Once);
        repository.Verify(x => x.RemoveStudentFromGroupAsync(group, user, It.IsAny<CancellationToken>()), Times.Once);
        repository.Verify(x => x.AddTeacherToGroupAsync(group, user, It.IsAny<CancellationToken>()), Times.Once);
        repository.Verify(x => x.AddTeachersToGroupAsync(group, users, It.IsAny<CancellationToken>()), Times.Once);
        repository.Verify(x => x.RemoveTeacherFromGroupAsync(group, user, It.IsAny<CancellationToken>()), Times.Once);
        repository.Verify(x => x.DeleteGroupAsync(group, It.IsAny<CancellationToken>()), Times.Once);
    }

    private CalendarEventService Calendar() =>
        new(_events.Object, _users.Object, _notifications.Object, _push.Object, NullLogger<CalendarEventService>.Instance);

    private static CalendarEventDto Event(string title) => new()
    {
        Title = title,
        EventType = CalendarEventType.Exam,
        StartsAtUtc = Start,
        EndsAtUtc = Start.AddHours(2),
        NotifyAtUtc = Start.AddHours(-1)
    };

    private static CalendarEventModel Model(string title) => new() { Title = title };

    private sealed class FixedJwt(Guid userId, UserRole role) : IJwtService
    {
        public GeneratedAccessTokenDto GenerateAccessToken(TokenUserDataDto userData) => throw new NotSupportedException();

        public CurrentTokenUserDto GetCurrentUser() => new(userId, role);
    }
}
