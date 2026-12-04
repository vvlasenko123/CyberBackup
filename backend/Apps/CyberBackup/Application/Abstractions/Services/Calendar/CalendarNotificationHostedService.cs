using Application.Abstractions.Services.Calendar.Contracts;
using Application.DTO.Calendar;
using Domain.Calendar;
using Domain.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Application.Abstractions.Services.Calendar;

/// <summary>
/// Фоновый сервис уведомлений календаря
/// </summary>
public sealed class CalendarNotificationHostedService : BackgroundService
{
    private const int DelayInSeconds = 60;
    private const int BatchSize = 100;

    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<CalendarNotificationHostedService> _logger;

    public CalendarNotificationHostedService(
        IServiceProvider serviceProvider,
        ILogger<CalendarNotificationHostedService> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessNotifications(stoppingToken);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Ошибка обработки уведомлений календаря");
            }

            await Task.Delay(TimeSpan.FromSeconds(DelayInSeconds), stoppingToken);
        }
    }

    /// <summary>
    /// Обработать уведомления: напоминание получают автор события и все, кто видит событие в календаре
    /// (студенты групп преподавателя; у события администратора — все студенты и преподаватели).
    /// Время в тексте — в часовом поясе занятий из <see cref="CalendarOptions"/>.
    /// </summary>
    private async Task ProcessNotifications(CancellationToken cancellationToken)
    {
        using var scope = _serviceProvider.CreateScope();

        var calendarEventRepository = scope.ServiceProvider.GetRequiredService<ICalendarEventRepository>();
        var notificationRepository = scope.ServiceProvider.GetRequiredService<INotificationRepository>();
        var notificationPushService = scope.ServiceProvider.GetRequiredService<INotificationPushService>();
        var userRepository = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var timeZone = (scope.ServiceProvider.GetService<IOptions<CalendarOptions>>()?.Value ?? new CalendarOptions())
            .ResolveTimeZone();

        var nowUtc = DateTimeOffset.UtcNow;

        var calendarEventList = await calendarEventRepository.GetForNotificationAsync(
            nowUtc,
            BatchSize,
            cancellationToken);

        foreach (var calendarEvent in calendarEventList)
        {
            var author = await userRepository.GetByIdAsync(calendarEvent.UserId, cancellationToken);
            var others = author is null
                ? []
                : await CalendarRecipients.GetAsync(userRepository, author.Id, author.Role,
                    includeAdminsForTeacherEvent: false, cancellationToken);
            var message = $"Скоро начнётся событие: {calendarEvent.Title} ({CalendarOptions.FormatLocal(calendarEvent.StartsAtUtc, timeZone)})";
            var notifications = others.Prepend(calendarEvent.UserId).Distinct()
                .Select(recipientId => new NotificationModel(
                    id: UUIDNext.Uuid.NewSequential(),
                    userId: recipientId,
                    calendarEventId: calendarEvent.Id,
                    title: "Напоминание о событии",
                    message: message,
                    isRead: false,
                    createdAtUtc: nowUtc))
                .ToList();

            // Сначала история, затем отметка: повтор после сбоя записи не создаст дублей,
            // а недоставленный push пользователь увидит в колокольчике при следующей загрузке
            await notificationRepository.CreateManyAsync(notifications, cancellationToken);
            await calendarEventRepository.SetNotifiedAsync(calendarEvent.Id, nowUtc, cancellationToken);

            foreach (var notification in notifications)
            {
                try
                {
                    await notificationPushService.SendToUserAsync(
                        notification.UserId,
                        new NotificationMessageDto(
                            Id: notification.Id,
                            Title: notification.Title,
                            Message: notification.Message,
                            CreatedAtUtc: notification.CreatedAtUtc),
                        cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    _logger.LogWarning(exception,
                        "Не удалось отправить напоминание о событии {CalendarEventId} пользователю {RecipientId}",
                        calendarEvent.Id, notification.UserId);
                }
            }
        }

        if (calendarEventList.Count > 0)
        {
            _logger.LogInformation(
                "Разослано напоминаний календаря: {Count}",
                calendarEventList.Count);
        }
    }
}
