using Application.Abstractions.Services.Laboratories.Contracts;
using Application.DTO.Laboratories;
using Domain.Laboratories.Enums;

namespace Application.Abstractions.Services.Laboratories;

/// <summary>
/// Выбор стратегии по режиму флага работы: общий хэш (<see cref="LaboratoryFlagVerifier"/>) или персональный
/// флаг (<see cref="PersonalLaboratoryFlagVerifier"/>). Лимит попыток CB-19 действует одинаково для обоих
/// </summary>
public sealed class LaboratoryFlagModeVerifier : ILaboratoryFlagVerifier
{
    private readonly LaboratoryFlagVerifier _static;
    private readonly PersonalLaboratoryFlagVerifier _personal;

    public LaboratoryFlagModeVerifier(LaboratoryFlagVerifier staticVerifier, PersonalLaboratoryFlagVerifier personalVerifier)
    {
        _static = staticVerifier;
        _personal = personalVerifier;
    }

    /// <inheritdoc />
    public Task<FlagVerificationResult> VerifyAsync(FlagVerificationRequest request, CancellationToken cancellationToken)
    {
        var result = request.Mode == LaboratoryFlagMode.Personal
            ? _personal.VerifyAsync(request, cancellationToken)
            : _static.VerifyAsync(request, cancellationToken);

        return result;
    }
}
