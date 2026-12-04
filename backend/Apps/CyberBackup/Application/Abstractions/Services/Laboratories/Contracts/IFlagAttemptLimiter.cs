using Application.DTO.Laboratories;

namespace Application.Abstractions.Services.Laboratories.Contracts;

/// <summary>
/// Лимит неверных попыток сдачи флага в скользящем окне
/// </summary>
public interface IFlagAttemptLimiter
{
    /// <summary>
    /// Текущее окно: момент, начало окна и лимит
    /// </summary>
    FlagAttemptWindow CurrentWindow();

    /// <summary>
    /// Состояние лимита по истории попыток на момент <paramref name="nowUtc"/>
    /// </summary>
    FlagAttemptStatus Evaluate(FlagAttemptHistory history, DateTimeOffset nowUtc);
}
