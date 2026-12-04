namespace Domain.Repositories;

/// <summary>
/// Счётчики запросов в фиксированном окне, общие для всех экземпляров API
/// </summary>
public interface IRateLimitCounterRepository
{
    /// <summary>
    /// Атомарно учесть запрос: если окно ключа закончилось, начать новое
    /// </summary>
    /// <returns>Число запросов в текущем окне с учётом этого и начало окна</returns>
    Task<RateLimitCounter> HitAsync(string key, DateTimeOffset nowUtc, TimeSpan window, CancellationToken cancellationToken);
}

/// <summary>
/// Состояние счётчика после запроса
/// </summary>
public sealed record RateLimitCounter(int Count, DateTimeOffset WindowStartedAtUtc);
