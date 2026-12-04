namespace Domain.Calendar;

/// <summary>
/// Окно выборки событий календаря: события, которые пересекаются с [From; To)
/// </summary>
public sealed record CalendarEventRange(DateTimeOffset From, DateTimeOffset To)
{
    /// <summary>Наибольшая длина окна: календарь показывает месяц, с запасом — год</summary>
    public static readonly TimeSpan MaxLength = TimeSpan.FromDays(400);
}
