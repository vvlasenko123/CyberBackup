using System.Security.Cryptography;
using System.Text;
using Domain.Repositories;

namespace Application.Abstractions.Services.Auth;

/// <summary>
/// Ограничение частоты запросов в фиксированном окне поверх общей таблицы счётчиков
/// </summary>
public interface IRequestRateLimiter
{
    /// <summary>
    /// Учесть запрос; при превышении лимита бросает <see cref="RequestRateLimitedException"/>
    /// </summary>
    Task EnsureAllowedAsync(string key, int limit, TimeSpan window, CancellationToken cancellationToken);
}

/// <inheritdoc />
public sealed class RequestRateLimiter(IRateLimitCounterRepository counters, TimeProvider time) : IRequestRateLimiter
{
    /// <inheritdoc />
    public async Task EnsureAllowedAsync(string key, int limit, TimeSpan window, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var counter = await counters.HitAsync(HashKey(key), now, window, cancellationToken);

        if (counter.Count > limit)
        {
            var retryAfter = counter.WindowStartedAtUtc + window - now;
            throw new RequestRateLimitedException(Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)));
        }
    }

    /// <summary>
    /// В базу уходит хэш: адреса и IP не хранятся в открытом виде
    /// </summary>
    private static string HashKey(string key)
    {
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    }
}
