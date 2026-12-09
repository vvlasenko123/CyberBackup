using Api.Controllers.Models.Request;
using Api.Controllers.Models.Response;
using Application.DTO.Calendar;
using Domain.Calendar;

namespace Api.Mappings;

/// <summary>
/// Явное отображение событий календаря: запрос → DTO, <see cref="CalendarEventModel"/> → ответ
/// </summary>
public static class CalendarEventMappings
{
    /// <summary>Запрос создания события → DTO события</summary>
    public static CalendarEventDto ToDto(this CreateCalendarEventRequest request) => new()
    {
        Title = request.Title,
        EventType = request.EventType,
        StartsAtUtc = request.StartsAtUtc,
        EndsAtUtc = request.EndsAtUtc,
        NotifyAtUtc = request.NotifyAtUtc
    };

    /// <summary>Событие → ответ API</summary>
    public static CalendarEventResponse ToResponse(this CalendarEventModel calendarEvent) => new(
        calendarEvent.Id,
        calendarEvent.UserId,
        calendarEvent.Title,
        calendarEvent.EventType,
        calendarEvent.Status,
        calendarEvent.StartsAtUtc,
        calendarEvent.EndsAtUtc,
        calendarEvent.NotifyAtUtc,
        calendarEvent.NotifiedAtUtc,
        calendarEvent.CreatedAtUtc,
        calendarEvent.UpdatedAtUtc);

    /// <summary>События → ответы API в том же порядке</summary>
    public static IReadOnlyCollection<CalendarEventResponse> ToResponses(this IEnumerable<CalendarEventModel> events) =>
        events.Select(ToResponse).ToList();
}
