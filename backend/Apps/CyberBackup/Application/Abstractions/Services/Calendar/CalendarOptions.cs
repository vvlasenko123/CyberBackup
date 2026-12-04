namespace Application.Abstractions.Services.Calendar;

/// <summary>
/// Настройки календаря (секция <c>CalendarOptions</c>)
/// </summary>
public sealed class CalendarOptions
{
    /// <summary>Часовой пояс по умолчанию — Екатеринбург (UTC+5), где идут занятия.</summary>
    public const string DefaultTimeZoneId = "Asia/Yekaterinburg";

    private static readonly TimeSpan DefaultOffset = TimeSpan.FromHours(5);

    /// <summary>
    /// Часовой пояс IANA, в котором время события пишется в тексте уведомлений (<c>CalendarOptions__TimeZoneId</c>)
    /// </summary>
    public string TimeZoneId { get; init; } = DefaultTimeZoneId;

    /// <summary>
    /// Часовой пояс из настроек; если в системе нет базы поясов или имя неизвестно — UTC+5
    /// </summary>
    public TimeZoneInfo ResolveTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(string.IsNullOrWhiteSpace(TimeZoneId) ? DefaultTimeZoneId : TimeZoneId);
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.CreateCustomTimeZone("UTC+05", DefaultOffset, "UTC+05", "UTC+05");
        }
    }

    /// <summary>
    /// Время события для текста уведомления: «дд.ММ.гггг ЧЧ:мм» в часовом поясе занятий
    /// </summary>
    public static string FormatLocal(DateTimeOffset utc, TimeZoneInfo timeZone)
        => TimeZoneInfo.ConvertTime(utc, timeZone).ToString("dd.MM.yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture);
}
