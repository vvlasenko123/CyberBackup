using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Запрос ведомости для преподавателя
/// </summary>
public sealed record GetTeacherGradebookRequest
{
    public string? GroupName { get; init; }
    public bool? IsExamAllowed { get; init; }
    public string? Search { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 20;
}

