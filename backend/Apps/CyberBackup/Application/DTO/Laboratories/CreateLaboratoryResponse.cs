using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Ответ создания лабораторной работы
/// </summary>
public sealed record CreateLaboratoryResponse
{
    public Guid Id { get; init; }
}

