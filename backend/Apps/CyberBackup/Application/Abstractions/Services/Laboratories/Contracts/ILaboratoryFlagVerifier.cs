using Application.DTO.Laboratories;

namespace Application.Abstractions.Services.Laboratories.Contracts;

/// <summary>
/// Проверка присланного флага. Стратегия получения ожидаемого значения скрыта здесь:
/// сейчас это общий хэш работы, персональные флаги (CB-18) добавляются новой реализацией
/// без изменения учёта попыток
/// </summary>
public interface ILaboratoryFlagVerifier
{
    /// <summary>
    /// Сравнить присланный флаг с ожидаемым значением для этого студента и работы
    /// </summary>
    Task<FlagVerificationResult> VerifyAsync(FlagVerificationRequest request, CancellationToken cancellationToken);
}
