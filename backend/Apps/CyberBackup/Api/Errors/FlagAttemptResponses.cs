using Application.Abstractions.Services.Laboratories;
using Infrastructure.Exceptions;

namespace Api.Errors;

/// <summary>
/// Тело ответа 429 при исчерпании попыток сдачи флага — в том же формате, что и у защиты пароля
/// </summary>
internal static class FlagAttemptResponses
{
    /// <summary>
    /// Тело ответа 429: остаток попыток всегда 0, время до разблокировки и момент разблокировки
    /// </summary>
    internal static ApiError Exceeded(FlagAttemptsExceededException exception)
    {
        return new AttemptLimitError(
            ErrorCodes.LaboratoryFlagAttemptsExceeded,
            exception.Message,
            0,
            exception.RetryAfterSeconds,
            exception.UnlockAtUtc);
    }
}
