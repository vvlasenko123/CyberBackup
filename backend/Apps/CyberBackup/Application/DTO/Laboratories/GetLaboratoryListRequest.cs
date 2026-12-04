using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Запрос списка лабораторных работ для студента
/// </summary>
public sealed record GetLaboratoryListRequest
{
    public string? Block { get; init; }
    public LaboratoryDifficulty? Difficulty { get; init; }
    public StudentLaboratoryStatus? Status { get; init; }
    public string? Search { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 20;
}

