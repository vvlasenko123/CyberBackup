namespace Application.DTO.Laboratories;

/// <summary>
/// Фильтры сводки очереди проверки — те же, что у списка отчетов (кроме статуса и страниц)
/// </summary>
public sealed record GetTeacherReportSummaryRequest
{
    public Guid? LaboratoryId { get; init; }
    public string? Search { get; init; }
    public string? GroupName { get; init; }
}
