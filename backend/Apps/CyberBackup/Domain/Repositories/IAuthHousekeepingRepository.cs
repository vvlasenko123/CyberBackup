namespace Domain.Repositories;

/// <summary>
/// Очистка устаревших записей входа и писем. Каждый метод удаляет не больше пачки строк по индексу
/// </summary>
public interface IAuthHousekeepingRepository
{
    /// <summary>Refresh-токены, истёкшие до <paramref name="cutoffUtc"/></summary>
    Task<int> PurgeRefreshTokensAsync(DateTimeOffset cutoffUtc, int batchSize, CancellationToken cancellationToken);

    /// <summary>Ссылки из писем (сброс пароля, подтверждение), истёкшие до <paramref name="cutoffUtc"/>, в том числе использованные</summary>
    Task<int> PurgeUserActionTokensAsync(DateTimeOffset cutoffUtc, int batchSize, CancellationToken cancellationToken);

    /// <summary>Отправленные и неотправленные письма, созданные до <paramref name="cutoffUtc"/></summary>
    Task<int> PurgeFinishedEmailsAsync(DateTimeOffset cutoffUtc, int batchSize, CancellationToken cancellationToken);

    /// <summary>Счётчики частоты, окно которых началось до <paramref name="cutoffUtc"/></summary>
    Task<int> PurgeRateLimitCountersAsync(DateTimeOffset cutoffUtc, int batchSize, CancellationToken cancellationToken);
}
