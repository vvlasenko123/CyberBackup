using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Детали отчета для преподавателя
/// </summary>
public sealed record GetTeacherReportDetailsResponse
{
    public Guid ReportId { get; init; }
    public TeacherReportLaboratoryDto Laboratory { get; init; } = new();
    public GradebookStudentDto Student { get; init; } = new();
    public LaboratoryReportStatus Status { get; init; }
    public int? Points { get; init; }
    public string? TeacherComment { get; init; }
    public bool AllowResubmit { get; init; }
    public IReadOnlyCollection<LaboratoryReportVersionDto> Versions { get; init; } = [];

    /// <summary>
    /// Последние попытки студента сдать чужой персональный флаг по этой работе (CB-18), не больше 20
    /// </summary>
    public IReadOnlyCollection<ForeignFlagAttemptDto> ForeignFlagAttempts { get; init; } = [];
}

