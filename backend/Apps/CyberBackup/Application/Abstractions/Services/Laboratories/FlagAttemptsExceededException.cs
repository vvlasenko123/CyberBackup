using Application.DTO.Laboratories;

namespace Application.Abstractions.Services.Laboratories;

/// <summary>
/// Неверных попыток сдачи флага больше лимита; присланный флаг при этом не проверялся и не записан
/// </summary>
public sealed class FlagAttemptsExceededException : Exception
{
    public FlagAttemptsExceededException(FlagAttemptStatus status)
        : base(Compose(status))
    {
        if (!status.IsLocked || status.UnlockAtUtc is null || status.RetryAfterSeconds is null)
        {
            throw new ArgumentException("Нет времени разблокировки", nameof(status));
        }

        UnlockAtUtc = status.UnlockAtUtc.Value;
        RetryAfterSeconds = status.RetryAfterSeconds.Value;
    }

    /// <summary>
    /// Когда снова можно сдавать флаг
    /// </summary>
    public DateTimeOffset UnlockAtUtc { get; }

    /// <summary>
    /// Через сколько секунд снова можно сдавать флаг
    /// </summary>
    public int RetryAfterSeconds { get; }

    private static string Compose(FlagAttemptStatus status)
    {
        var seconds = status.RetryAfterSeconds ?? 0;
        var wait = seconds >= 60
            ? $"{(int)Math.Ceiling(seconds / 60d)} мин"
            : $"{seconds} с";

        return $"Слишком много неверных попыток. Повторите через {wait}";
    }
}
