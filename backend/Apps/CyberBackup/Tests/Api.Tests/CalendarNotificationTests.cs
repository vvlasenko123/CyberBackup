using Application.Abstractions.Services.Calendar;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.DTO.Calendar;
using Domain.Calendar;
using Domain.Calendar.Enums;
using Domain.Repositories;
using Domain.User;
using Domain.User.Enums;
using Domain.User.ValueObjects;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Api.Tests;

/// <summary>
/// Напоминания календаря: L-20 — получают автор и все, кто видит событие; L-19 — время в часовом поясе занятий
/// из настроек, а не жёстко UTC+3; сбой записи оставляет событие на повтор, сбой push — нет (история уже есть).
/// </summary>
public sealed class CalendarNotificationTests
{
    // 16:40 по Екатеринбургу (UTC+5) — в тексте не должно быть 14:40 (UTC+3)
    private static readonly DateTimeOffset StartsAtUtc = new(2026, 12, 4, 11, 40, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("success")]
    [InlineData("storage-failure")]
    [InlineData("push-failure")]
    public async Task Teacher_event_reminds_author_and_students_of_their_groups(string scenario)
    {
        var teacher = Guid.NewGuid();
        var students = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var harness = new Harness(teacher, UserRole.Teacher, scenario);
        harness.Users.Setup(x => x.GetStudentIdsByTeacherAsync(teacher, It.IsAny<CancellationToken>())).ReturnsAsync(students);

        await harness.RunAsync();

        Assert.Equal(scenario switch
        {
            "storage-failure" => ["store"],
            _ => new[] { "store", "mark", "push", "push", "push" },
        }, harness.Calls);
        Assert.Equal([teacher, .. students], harness.Stored.Select(x => x.UserId));
        Assert.All(harness.Stored, x =>
        {
            Assert.Equal(harness.Event.Id, x.CalendarEventId);
            Assert.False(x.IsRead);
            Assert.Equal("Скоро начнётся событие: Защита (04.12.2026 16:40)", x.Message);
        });
        Assert.Equal(scenario == "storage-failure" ? [] : harness.Stored.Select(x => x.UserId), harness.Pushed);
        // Админов о каждой паре преподавателя не будим: они получили уведомление о создании события
        harness.Users.Verify(x => x.GetUserIdsByRolesAsync(It.IsAny<IEnumerable<int>>(), It.IsAny<CancellationToken>()), Times.Never());
        harness.Calendar.Verify(x => x.SetNotifiedAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            scenario == "storage-failure" ? Times.Never() : Times.Once());
    }

    [Fact]
    public async Task Admin_event_reminds_everyone_once_and_the_time_zone_comes_from_options()
    {
        var admin = Guid.NewGuid();
        var everyone = new[] { Guid.NewGuid(), admin, Guid.NewGuid() };
        var harness = new Harness(admin, UserRole.Admin, "success", new CalendarOptions { TimeZoneId = "Europe/Moscow" });
        harness.Users.Setup(x => x.GetUserIdsByRolesAsync(It.IsAny<IEnumerable<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(everyone);

        await harness.RunAsync();

        Assert.Equal([admin, everyone[0], everyone[2]], harness.Stored.Select(x => x.UserId));
        Assert.All(harness.Stored, x => Assert.EndsWith("(04.12.2026 14:40)", x.Message));
    }

    [Fact]
    public void Unknown_time_zone_falls_back_to_utc_plus_five()
    {
        var zone = new CalendarOptions { TimeZoneId = "Nowhere/Unknown" }.ResolveTimeZone();

        Assert.Equal("04.12.2026 16:40", CalendarOptions.FormatLocal(StartsAtUtc, zone));
    }

    private sealed class Harness
    {
        private readonly CalendarOptions? _options;
        private readonly TaskCompletionSource _completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly string _scenario;

        public Harness(Guid authorId, UserRole role, string scenario, CalendarOptions? options = null)
        {
            _scenario = scenario;
            _options = options;
            var now = DateTimeOffset.UtcNow;
            Event = new CalendarEventModel(Guid.NewGuid(), authorId, "Защита", default(CalendarEventType),
                default(CalendarEventStatus), StartsAtUtc, StartsAtUtc.AddHours(2), now, null, now, now);
            Users.Setup(x => x.GetByIdAsync(authorId, It.IsAny<CancellationToken>())).ReturnsAsync(new UserModel(authorId,
                new Email("author@urfu.ru"), new FullName("Автор События"), new PasswordHash("x"), role, true, false, null,
                now, now, null, null, null, null, null));
            Calendar.Setup(x => x.GetForNotificationAsync(It.IsAny<DateTimeOffset>(), 100, It.IsAny<CancellationToken>()))
                .ReturnsAsync([Event]);
            Notifications.Setup(x => x.CreateManyAsync(It.IsAny<IReadOnlyCollection<NotificationModel>>(), It.IsAny<CancellationToken>()))
                .Returns((IReadOnlyCollection<NotificationModel> batch, CancellationToken _) =>
                {
                    Calls.Add("store");
                    Stored.AddRange(batch);
                    if (_scenario != "storage-failure") return Task.CompletedTask;
                    _completed.TrySetResult();
                    return Task.FromException(new InvalidOperationException("Storage unavailable"));
                });
            Calendar.Setup(x => x.SetNotifiedAsync(Event.Id, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
                .Callback(() => Calls.Add("mark")).Returns(Task.CompletedTask);
            Push.Setup(x => x.SendToUserAsync(It.IsAny<Guid>(), It.IsAny<NotificationMessageDto>(), It.IsAny<CancellationToken>()))
                .Returns((Guid user, NotificationMessageDto message, CancellationToken _) =>
                {
                    Calls.Add("push");
                    Pushed.Add(user);
                    Assert.Contains(Stored, x => x.Id == message.Id && x.Message == message.Message);
                    if (Pushed.Count == Stored.Count) _completed.TrySetResult();
                    return _scenario == "push-failure"
                        ? Task.FromException(new InvalidOperationException("Transport unavailable"))
                        : Task.CompletedTask;
                });
        }

        public CalendarEventModel Event { get; }
        public Mock<ICalendarEventRepository> Calendar { get; } = new();
        public Mock<INotificationRepository> Notifications { get; } = new();
        public Mock<INotificationPushService> Push { get; } = new();
        public Mock<IUserRepository> Users { get; } = new();
        public List<string> Calls { get; } = [];
        public List<NotificationModel> Stored { get; } = [];
        public List<Guid> Pushed { get; } = [];

        public async Task RunAsync()
        {
            var services = new ServiceCollection().AddSingleton(Calendar.Object).AddSingleton(Notifications.Object)
                .AddSingleton(Push.Object).AddSingleton(Users.Object);
            if (_options is not null) services.AddSingleton(Options.Create(_options));
            using var provider = services.BuildServiceProvider();
            using var service = new CalendarNotificationHostedService(provider, NullLogger<CalendarNotificationHostedService>.Instance);
            await service.StartAsync(default);
            try { await _completed.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
            finally { await service.StopAsync(default); }
        }
    }
}
