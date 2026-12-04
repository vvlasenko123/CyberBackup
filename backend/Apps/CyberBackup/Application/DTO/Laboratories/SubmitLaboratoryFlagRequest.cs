using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Запрос сдачи флага
/// </summary>
public sealed record SubmitLaboratoryFlagRequest
{
    public string Flag { get; init; } = string.Empty;
}

