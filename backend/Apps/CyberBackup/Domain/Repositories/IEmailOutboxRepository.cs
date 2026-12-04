using Domain.Mail;

namespace Domain.Repositories;

/// <summary>
/// Очередь исходящих писем. Рассчитана на несколько экземпляров API: письма берутся в аренду через
/// FOR UPDATE SKIP LOCKED, поэтому два обработчика не получают одно письмо
/// </summary>
public interface IEmailOutboxRepository
{
    /// <summary>
    /// Поставить письмо в очередь на указанный адрес
    /// </summary>
    Task EnqueueAsync(string recipient, OutboxEmail mail, CancellationToken cancellationToken);

    /// <summary>
    /// Взять в аренду до <paramref name="batchSize"/> писем, готовых к отправке, и увеличить счётчик попыток.
    /// Письмо, аренда которого истекла (обработчик упал), снова становится доступным
    /// </summary>
    Task<IReadOnlyList<OutboxMessage>> ClaimAsync(int batchSize, DateTimeOffset nowUtc, TimeSpan lease,
        CancellationToken cancellationToken);

    /// <summary>
    /// Отметить письмо отправленным и стереть тело (в нём одноразовая ссылка)
    /// </summary>
    Task<bool> MarkSentAsync(Guid id, Guid leaseId, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>
    /// Вернуть письмо в очередь до <paramref name="nextAttemptAtUtc"/>
    /// </summary>
    Task<bool> ScheduleRetryAsync(Guid id, Guid leaseId, DateTimeOffset nextAttemptAtUtc, string error,
        CancellationToken cancellationToken);

    /// <summary>
    /// Отметить письмо окончательно не отправленным и стереть тело
    /// </summary>
    Task<bool> MarkFailedAsync(Guid id, Guid leaseId, DateTimeOffset nowUtc, string error,
        CancellationToken cancellationToken);

    /// <summary>
    /// Сколько писем ждут отправки или обрабатываются (pending + processing) — для метрики очереди (CB-11)
    /// </summary>
    Task<long> CountQueuedAsync(CancellationToken cancellationToken);
}
