using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Ответ сдачи флага
/// </summary>
public sealed record SubmitLaboratoryFlagResponse
{
    public bool IsCorrect { get; init; }
    public string Message { get; init; } = string.Empty;
    public int EarnedPoints { get; init; }
    public string Status { get; init; } = string.Empty;

    /// <summary>
    /// Сколько неверных попыток осталось в окне; null — флаг принят, лимит больше не действует
    /// </summary>
    public int? RemainingAttempts { get; init; }

    /// <summary>
    /// Через сколько секунд снова можно сдавать, если эта попытка исчерпала лимит
    /// </summary>
    public int? RetryAfterSeconds { get; init; }

    /// <summary>
    /// Когда снова можно сдавать, если эта попытка исчерпала лимит
    /// </summary>
    public DateTimeOffset? UnlockAtUtc { get; init; }
}

