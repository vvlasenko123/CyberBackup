using Application.Abstractions.Services.Analytics.Contracts;
using Application.DTO.Analytics;
using Infrastructure.Core.Controllers.Public;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Security.Auth.Admin.Constants;

namespace Api.Controllers;

/// <summary>Аналитика успеваемости групп преподавателя (CB-22).</summary>
[ApiController]
[Authorize(Roles = AuthRoleNames.Teacher + "," + AuthRoleNames.AdminOrSuperAdmin)]
[Route("api/v1/teacher/analytics")]
public sealed class TeacherAnalyticsController(IGroupAnalyticsService analytics) : PublicController
{
    /// <summary>
    /// Аналитика группы: сводка, распределение баллов, динамика по неделям за период и проблемные работы.
    /// Преподаватель — только свои группы (чужая или несуществующая — 404 group.not_found), администратор — любые.
    /// Период — даты from/to (yyyy-MM-dd, включительно, UTC), не длиннее 53 недель; по умолчанию — последние 12 недель.
    /// </summary>
    [HttpGet("groups/{groupId:guid}")]
    public async Task<IActionResult> GetGroupAnalytics(
        Guid groupId,
        [FromQuery] GetGroupAnalyticsRequest request,
        CancellationToken cancellationToken)
    {
        var result = await analytics.GetGroupAnalyticsAsync(groupId, request, cancellationToken);

        return Ok(result);
    }
}
