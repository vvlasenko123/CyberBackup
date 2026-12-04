using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Запрос списка лабораторных для преподавателя
/// </summary>
public sealed record GetTeacherLaboratoryListRequest
{
    public string? Block { get; init; }
    public LaboratoryDifficulty? Difficulty { get; init; }
    public bool? IsPublished { get; init; }
    public string? Search { get; init; }

    /// <summary>
    /// true — только архив, иначе — только активные работы (CB-21)
    /// </summary>
    public bool? Archived { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 20;
}

