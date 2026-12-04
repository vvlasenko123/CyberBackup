using Domain.Calendar;

namespace Application.Abstractions.UseCases.Calendar.Contracts;

/// <summary>
/// Менеджер получения событий календаря
/// </summary>
public interface IGetCalendarEventsUseCaseManager
{
    /// <summary>
    /// Получить события календаря текущего пользователя; <paramref name="range"/> — только пересекающиеся с окном
    /// </summary>
    Task<IReadOnlyCollection<CalendarEventModel>> Execute(CalendarEventRange? range, CancellationToken cancellationToken);
}