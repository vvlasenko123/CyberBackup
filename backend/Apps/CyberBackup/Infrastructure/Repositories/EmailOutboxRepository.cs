using Application.Abstractions.Services.Mail;
using Domain.Mail;
using Domain.Repositories;
using Infrastructure.Database.Connection.Contracts;

namespace Infrastructure.Repositories;

/// <inheritdoc />
public sealed class EmailOutboxRepository : IEmailOutboxRepository
{
    private readonly IAsyncDbConnection _connection;
    private readonly EmailBodyProtector _protector;

    public EmailOutboxRepository(IAsyncDbConnection connection, EmailBodyProtector protector)
    {
        _connection = connection;
        _protector = protector;
    }

    /// <inheritdoc />
    public Task EnqueueAsync(string recipient, OutboxEmail mail, CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO email_outbox (id, kind, recipient, subject, html_body, text_body, status, attempts,
                next_attempt_at_utc, created_at_utc, expires_at_utc)
            VALUES (@Id, @Kind, @Recipient, @Subject, @HtmlBody, @TextBody, 'pending', 0,
                @CreatedAtUtc, @CreatedAtUtc, @ExpiresAtUtc);
            """;

        return _connection.ExecuteAsync(sql, new
        {
            mail.Id, mail.Kind, Recipient = recipient, mail.Subject,
            HtmlBody = _protector.Protect(mail.Id, mail.HtmlBody), TextBody = _protector.Protect(mail.Id, mail.TextBody),
            mail.CreatedAtUtc, mail.ExpiresAtUtc
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OutboxMessage>> ClaimAsync(int batchSize, DateTimeOffset nowUtc, TimeSpan lease,
        CancellationToken cancellationToken)
    {
        // ix_email_outbox_due. SKIP LOCKED: параллельные обработчики (другие экземпляры API) пропускают строки,
        // которые сейчас берёт в аренду кто-то другой. Аренда — сдвиг next_attempt_at_utc на срок аренды:
        // упавший обработчик не держит письмо дольше этого срока
        const string sql = """
            WITH due AS (
                SELECT id FROM email_outbox
                WHERE status IN ('pending', 'processing') AND next_attempt_at_utc <= @NowUtc
                ORDER BY next_attempt_at_utc
                LIMIT @BatchSize
                FOR UPDATE SKIP LOCKED
            )
            UPDATE email_outbox o
            SET status = 'processing', attempts = o.attempts + 1, lease_id = @LeaseId,
                next_attempt_at_utc = @LeaseUntilUtc
            FROM due
            WHERE o.id = due.id
            RETURNING o.id AS "Id", o.lease_id AS "LeaseId", o.kind AS "Kind", o.recipient AS "Recipient",
                o.subject AS "Subject", o.html_body AS "HtmlBody", o.text_body AS "TextBody",
                o.attempts AS "Attempts", o.expires_at_utc AS "ExpiresAtUtc";
            """;

        var rows = await _connection.QueryAsync<OutboxRow>(sql, new
        {
            NowUtc = nowUtc,
            BatchSize = batchSize,
            LeaseId = Guid.NewGuid(),
            LeaseUntilUtc = nowUtc + lease
        }, cancellationToken);

        return rows
            .Select(x => new OutboxMessage(x.Id, x.LeaseId, x.Kind, x.Recipient, x.Subject, x.HtmlBody, x.TextBody,
                x.Attempts, x.ExpiresAtUtc))
            .ToList();
    }

    /// <inheritdoc />
    public async Task<long> CountQueuedAsync(CancellationToken cancellationToken)
    {
        // Частичный индекс ix_email_outbox_due покрывает ровно эти статусы: счёт не читает отправленные письма
        const string sql = """
            SELECT count(*) FROM email_outbox WHERE status IN ('pending', 'processing');
            """;

        return await _connection.QueryFirstOrDefaultAsync<long>(sql, null, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> MarkSentAsync(Guid id, Guid leaseId, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        // Тело письма содержит одноразовую ссылку: после отправки оно больше не нужно и не хранится
        const string sql = """
            UPDATE email_outbox
            SET status = 'sent', sent_at_utc = @NowUtc, html_body = '', text_body = '', lease_id = NULL, last_error = NULL
            WHERE id = @Id AND lease_id = @LeaseId AND status = 'processing';
            """;

        return await _connection.ExecuteAsync(sql, new { Id = id, LeaseId = leaseId, NowUtc = nowUtc }, cancellationToken) > 0;
    }

    /// <inheritdoc />
    public async Task<bool> ScheduleRetryAsync(Guid id, Guid leaseId, DateTimeOffset nextAttemptAtUtc, string error,
        CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE email_outbox
            SET status = 'pending', next_attempt_at_utc = @NextAttemptAtUtc, last_error = @Error, lease_id = NULL
            WHERE id = @Id AND lease_id = @LeaseId AND status = 'processing';
            """;

        return await _connection.ExecuteAsync(sql,
            new { Id = id, LeaseId = leaseId, NextAttemptAtUtc = nextAttemptAtUtc, Error = error }, cancellationToken) > 0;
    }

    /// <inheritdoc />
    public async Task<bool> MarkFailedAsync(Guid id, Guid leaseId, DateTimeOffset nowUtc, string error,
        CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE email_outbox
            SET status = 'failed', html_body = '', text_body = '', last_error = @Error, lease_id = NULL,
                next_attempt_at_utc = @NowUtc
            WHERE id = @Id AND lease_id = @LeaseId AND status = 'processing';
            """;

        return await _connection.ExecuteAsync(sql, new { Id = id, LeaseId = leaseId, NowUtc = nowUtc, Error = error },
            cancellationToken) > 0;
    }

    private sealed class OutboxRow
    {
        public Guid Id { get; init; }
        public Guid LeaseId { get; init; }
        public string Kind { get; init; } = string.Empty;
        public string Recipient { get; init; } = string.Empty;
        public string Subject { get; init; } = string.Empty;
        public string HtmlBody { get; init; } = string.Empty;
        public string TextBody { get; init; } = string.Empty;
        public int Attempts { get; init; }
        public DateTimeOffset? ExpiresAtUtc { get; init; }
    }
}
