using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Запрос списка отчетов для преподавателя
/// </summary>
public sealed record GetTeacherReportListRequest
{
    public LaboratoryReportStatus? Status { get; init; }

    /// <summary>
    /// Только отчёты, которые ждут решения (отправлен или взят в проверку) — очередь «Проверка»
    /// </summary>
    public bool Pending { get; init; }

    public Guid? LaboratoryId { get; init; }

    /// <summary>
    /// Подстрока имени студента или названия работы
    /// </summary>
    public string? Search { get; init; }

    public string? GroupName { get; init; }

    /// <summary>
    /// Порядок по дате последней версии; очередь проверки идёт от старых к новым
    /// </summary>
    public TeacherReportSort Sort { get; init; } = TeacherReportSort.Newest;

    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 20;
}

/// <summary>
/// Порядок списка отчетов преподавателя
/// </summary>
public enum TeacherReportSort
{
    Newest = 0,
    Oldest = 1
}
