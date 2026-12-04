using Application.DTO.Analytics;

namespace Application.Abstractions.Services.Analytics.Contracts;

/// <summary>Аналитика успеваемости группы для преподавателя.</summary>
public interface IGroupAnalyticsService
{
    /// <summary>Сводка, распределение баллов, динамика по неделям и проблемные работы группы.</summary>
    Task<GroupAnalyticsResponse> GetGroupAnalyticsAsync(
        Guid groupId,
        GetGroupAnalyticsRequest request,
        CancellationToken cancellationToken);
}
