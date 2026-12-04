namespace Application.Abstractions.Services.Auth;

/// <summary>
/// Слишком много запросов: ответ 429 с Retry-After
/// </summary>
public sealed class RequestRateLimitedException(int retryAfterSeconds)
    : Exception($"Слишком много запросов. Повторите через {retryAfterSeconds} с")
{
    public int RetryAfterSeconds { get; } = retryAfterSeconds;
}
