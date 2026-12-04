using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Подсказка лабораторной работы
/// </summary>
public sealed record LaboratoryHintDto
{
    public Guid Id { get; init; }
    public int OrderNumber { get; init; }
    public string? Title { get; init; }
    public int PenaltyPoints { get; init; }
    public bool IsOpened { get; init; }
    public string? Text { get; init; }
}

