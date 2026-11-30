using Application.Abstractions.Services.Calendar;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.DTO.Calendar;
using Domain.Calendar;
using Domain.Calendar.Enums;
using Domain.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Api.Tests;

public sealed class CalendarNotificationTests
{
    [Theory]
    [InlineData("success")]
    [InlineData("storage-failure")]
    [InlineData("push-failure")]
    public async Task Reminder_is_stored_then_delivered_then_marked_notified_and_failures_leave_event_retryable(string scenario)
    {
        var now = DateTimeOffset.UtcNow;
        var calendarEvent = new CalendarEventModel(Guid.NewGuid(), Guid.NewGuid(), "Lab deadline",
            default(CalendarEventType), default(CalendarEventStatus), now.AddHours(1), now.AddHours(2),
            now, null, now, now);
        var calendar = new Mock<ICalendarEventRepository>();
        var notifications = new Mock<INotificationRepository>();
        var push = new Mock<INotificationPushService>();
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new List<string>();
        NotificationModel? stored = null;
        NotificationMessageDto? delivered = null;
        calendar.Setup(x => x.GetForNotificationAsync(It.IsAny<DateTimeOffset>(), 100, It.IsAny<CancellationToken>()))
            .ReturnsAsync([calendarEvent]);
        notifications.Setup(x => x.CreateAsync(It.IsAny<NotificationModel>(), It.IsAny<CancellationToken>()))
            .Returns((NotificationModel notification, CancellationToken _) => {
                calls.Add("store"); stored = notification;
                if (scenario != "storage-failure") return Task.CompletedTask;
                completed.TrySetResult();
                return Task.FromException(new InvalidOperationException("Storage unavailable"));
            });
        push.Setup(x => x.SendToUserAsync(calendarEvent.UserId, It.IsAny<NotificationMessageDto>(), It.IsAny<CancellationToken>()))
            .Returns((Guid _, NotificationMessageDto notification, CancellationToken _) => {
                calls.Add("push"); delivered = notification;
                if (scenario != "push-failure") return Task.CompletedTask;
                completed.TrySetResult();
                return Task.FromException(new InvalidOperationException("Transport unavailable"));
            });
        calendar.Setup(x => x.SetNotifiedAsync(calendarEvent.Id, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback(() => { calls.Add("mark"); completed.TrySetResult(); }).Returns(Task.CompletedTask);
        using var provider = new ServiceCollection().AddSingleton(calendar.Object).AddSingleton(notifications.Object)
            .AddSingleton(push.Object).BuildServiceProvider();
        using var service = new CalendarNotificationHostedService(provider, NullLogger<CalendarNotificationHostedService>.Instance);
        await service.StartAsync(default);
        try { await completed.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
        finally { await service.StopAsync(default); }

        Assert.Equal(scenario switch {
            "storage-failure" => ["store"],
            "push-failure" => ["store", "push"],
            _ => new[] { "store", "push", "mark" },
        }, calls);
        Assert.NotNull(stored);
        Assert.Equal(calendarEvent.UserId, stored.UserId);
        Assert.Equal(calendarEvent.Id, stored.CalendarEventId);
        Assert.False(stored.IsRead);
        Assert.Contains(calendarEvent.Title, stored.Message);
        if (delivered is not null) {
            Assert.Equal(stored.Id, delivered.Id);
            Assert.Equal(stored.Title, delivered.Title);
            Assert.Equal(stored.Message, delivered.Message);
        }
        calendar.Verify(x => x.SetNotifiedAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            scenario == "success" ? Times.Once() : Times.Never());
    }
}
