using Application.DTO.Analytics;

namespace Application.Abstractions.Services.Analytics.Contracts;

/// <summary>Агрегаты аналитики группы, посчитанные в SQL.</summary>
public interface IGroupAnalyticsRepository
{
    /// <summary>
    /// Аналитика группы. Возвращает null, если группы нет или преподаватель не ведёт её
    /// (доступ проверяется в том же SQL; <paramref name="includeAll"/> — администратор).
    /// </summary>
    Task<GroupAnalyticsResponse?> GetGroupAnalyticsAsync(
        Guid groupId,
        AnalyticsPeriod period,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken);
}
