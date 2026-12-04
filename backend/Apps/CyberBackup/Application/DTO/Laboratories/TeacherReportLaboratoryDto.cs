using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Лабораторная работа в отчете преподавателя
/// </summary>
public sealed record TeacherReportLaboratoryDto
{
    public Guid Id { get; init; }
    public string Title { get; init; } = string.Empty;
    public int MaxPoints { get; init; }
}

