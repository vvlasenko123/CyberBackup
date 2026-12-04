using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Запрос проверки отчета
/// </summary>
public sealed record ReviewLaboratoryReportRequest
{
    public LaboratoryReportStatus Status { get; init; }
    public int? Points { get; init; }
    public string? Comment { get; init; }
    public bool AllowResubmit { get; init; }
}

