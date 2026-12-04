using Infrastructure.Exceptions;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.DTO.Calendar;
using Domain.Calendar;
using Domain.Calendar.Enums;
using Domain.Repositories;
using Domain.User.Enums;
using Microsoft.Extensions.Logging;

namespace Application.Abstractions.Services.Calendar;

/// <inheritdoc />
public sealed class CalendarEventService : ICalendarEventService
{
    private readonly ICalendarEventRepository _calendarEventRepository;
    private readonly IUserRepository _userRepository;
    private readonly INotificationRepository _notificationRepository;
    private readonly INotificationPushService _notificationPush;
    private readonly ILogger<CalendarEventService> _logger;

    public CalendarEventService(
        ICalendarEventRepository calendarEventRepository,
        IUserRepository userRepository,
        INotificationRepository notificationRepository,
        INotificationPushService notificationPush,
        ILogger<CalendarEventService> logger)
    {
        _calendarEventRepository = calendarEventRepository;
        _userRepository = userRepository;
        _notificationRepository = notificationRepository;
        _notificationPush = notificationPush;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<CalendarEventModel> Create(CalendarEventDto request, Guid userId, UserRole creatorRole, CancellationToken cancellationToken)
    {
        Validate(request);

        var nowUtc = DateTimeOffset.UtcNow;

        var calendarEvent = new CalendarEventModel(
            id: UUIDNext.Uuid.NewSequential(),
            userId: userId,
            title: request.Title.Trim(),
            eventType: request.EventType,
            status: CalendarEventStatus.Active,
            startsAtUtc: request.StartsAtUtc.ToUniversalTime(),
            endsAtUtc: request.EndsAtUtc.ToUniversalTime(),
            notifyAtUtc: request.NotifyAtUtc?.ToUniversalTime(),
            notifiedAtUtc: null,
            createdAtUtc: nowUtc,
            updatedAtUtc: nowUtc);

        await _calendarEventRepository.CreateAsync(calendarEvent, cancellationToken);

        try
        {
            await SendCreationNotificationsAsync(calendarEvent, userId, creatorRole, cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Не удалось разослать уведомления о создании события календаря {CalendarEventId}",
                calendarEvent.Id);
        }

        return calendarEvent;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<CalendarEventModel>> GetByUserId(Guid userId, CancellationToken cancellationToken)
    {
        return await _calendarEventRepository.GetByUserIdAsync(userId, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<CalendarEventModel>> GetAll(CalendarEventRange? range, CancellationToken cancellationToken)
    {
        return await _calendarEventRepository.GetAllAsync(range, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<CalendarEventModel>> GetStudentEvents(Guid studentId, CalendarEventRange? range, CancellationToken cancellationToken)
    {
        return await _calendarEventRepository.GetStudentEventsAsync(studentId, range, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<CalendarEventModel>> GetTeacherEvents(Guid teacherId, CalendarEventRange? range, CancellationToken cancellationToken)
    {
        return await _calendarEventRepository.GetTeacherEventsAsync(teacherId, range, cancellationToken);
    }

    /// <inheritdoc />
    public Task DeleteAsync(Guid id, Guid userId, bool isAdmin, CancellationToken cancellationToken)
    {
        if (isAdmin)
        {
            return _calendarEventRepository.DeleteByIdAsync(id, cancellationToken);
        }

        return _calendarEventRepository.DeleteAsync(id, userId, cancellationToken);
    }

    private async Task SendCreationNotificationsAsync(
        CalendarEventModel calendarEvent,
        Guid creatorId,
        UserRole creatorRole,
        CancellationToken cancellationToken)
    {
        IReadOnlyCollection<Guid> recipientIds;

        if (creatorRole is UserRole.Admin or UserRole.SuperAdmin)
        {
            recipientIds = await _userRepository.GetUserIdsByRolesAsync(
                [(int)UserRole.Student, (int)UserRole.Teacher],
                cancellationToken);
        }
        else if (creatorRole == UserRole.Teacher)
        {
            var studentIds = await _userRepository.GetStudentIdsByTeacherAsync(creatorId, cancellationToken);
            var adminIds = await _userRepository.GetUserIdsByRolesAsync(
                [(int)UserRole.Admin, (int)UserRole.SuperAdmin],
                cancellationToken);

            recipientIds = studentIds.Concat(adminIds).Distinct().ToList();
        }
        else
        {
            return;
        }

        var title = "Новое событие в календаре";
        var startsLocal = calendarEvent.StartsAtUtc.ToOffset(TimeSpan.FromHours(3));
        var message = $"{calendarEvent.Title} — {startsLocal:dd.MM.yyyy HH:mm}";
        var nowUtc = DateTimeOffset.UtcNow;
        var notifications = recipientIds
            .Where(recipientId => recipientId != creatorId)
            .Select(recipientId => new NotificationModel(UUIDNext.Uuid.NewSequential(), recipientId, calendarEvent.Id,
                title, message, false, nowUtc))
            .ToList();
        if (notifications.Count == 0) return;

        // Событие администратора получают все студенты и преподаватели: одна вставка вместо запроса на каждого
        try
        {
            await _notificationRepository.CreateManyAsync(notifications, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Событие уже создано: без сохранённых уведомлений не доставляем и push, чтобы история совпадала с ними
            _logger.LogWarning(exception, "Не удалось сохранить уведомления о событии {CalendarEventId} ({Count} получателей)",
                calendarEvent.Id, notifications.Count);
            return;
        }

        foreach (var notification in notifications)
        {
            try
            {
                var dto = new NotificationMessageDto(notification.Id, title, message, nowUtc);
                await _notificationPush.SendToUserAsync(notification.UserId, dto, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogWarning(
                    exception,
                    "Не удалось отправить уведомление о событии {CalendarEventId} пользователю {RecipientId}",
                    calendarEvent.Id,
                    notification.UserId);
            }
        }
    }

    /// <summary>
    /// Проверить событие календаря
    /// </summary>
    private static void Validate(CalendarEventDto request)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            throw new BusinessException(ErrorCodes.CalendarTitleRequired, "Название события не должно быть пустым");
        }

        if (request.Title.Trim().Length > 255)
        {
            throw new BusinessException(ErrorCodes.CalendarTitleTooLong, "Название события слишком длинное");
        }

        if (request.EndsAtUtc <= request.StartsAtUtc)
        {
            throw new BusinessException(ErrorCodes.CalendarInvalidDates, "Дата окончания события должна быть больше даты начала");
        }

        if (request.NotifyAtUtc is not null && request.NotifyAtUtc > request.StartsAtUtc)
        {
            throw new BusinessException(ErrorCodes.CalendarInvalidNotificationDate, "Дата уведомления не может быть позже даты начала события");
        }
    }
}
