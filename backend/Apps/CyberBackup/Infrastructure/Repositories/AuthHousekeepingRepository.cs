using Domain.Repositories;
using Infrastructure.Database.Connection.Contracts;

namespace Infrastructure.Repositories;

/// <inheritdoc />
/// <remarks>
/// Пачка выбирается по индексу с FOR UPDATE SKIP LOCKED: очистка на нескольких экземплярах API не ждёт друг друга
/// и не мешает ротации токенов
/// </remarks>
public sealed class AuthHousekeepingRepository : IAuthHousekeepingRepository
{
    private readonly IAsyncDbConnection _connection;

    public AuthHousekeepingRepository(IAsyncDbConnection connection)
    {
        _connection = connection;
    }

    /// <inheritdoc />
    public Task<int> PurgeRefreshTokensAsync(DateTimeOffset cutoffUtc, int batchSize, CancellationToken cancellationToken)
    {
        // ix_refresh_tokens_expires_at_utc
        const string sql = """
            DELETE FROM refresh_tokens
            WHERE id IN (
                SELECT id FROM refresh_tokens
                WHERE expires_at_utc < @CutoffUtc
                ORDER BY expires_at_utc
                LIMIT @BatchSize
                FOR UPDATE SKIP LOCKED
            );
            """;
        return _connection.ExecuteAsync(sql, new { CutoffUtc = cutoffUtc, BatchSize = batchSize }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<int> PurgeUserActionTokensAsync(DateTimeOffset cutoffUtc, int batchSize, CancellationToken cancellationToken)
    {
        // ix_user_action_tokens_expires_at_utc
        const string sql = """
            DELETE FROM user_action_tokens
            WHERE id IN (
                SELECT id FROM user_action_tokens
                WHERE expires_at_utc < @CutoffUtc
                ORDER BY expires_at_utc
                LIMIT @BatchSize
                FOR UPDATE SKIP LOCKED
            );
            """;
        return _connection.ExecuteAsync(sql, new { CutoffUtc = cutoffUtc, BatchSize = batchSize }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<int> PurgeFinishedEmailsAsync(DateTimeOffset cutoffUtc, int batchSize, CancellationToken cancellationToken)
    {
        // ix_email_outbox_finished
        const string sql = """
            DELETE FROM email_outbox
            WHERE id IN (
                SELECT id FROM email_outbox
                WHERE status IN ('sent', 'failed') AND created_at_utc < @CutoffUtc
                ORDER BY created_at_utc
                LIMIT @BatchSize
                FOR UPDATE SKIP LOCKED
            );
            """;
        return _connection.ExecuteAsync(sql, new { CutoffUtc = cutoffUtc, BatchSize = batchSize }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<int> PurgeRateLimitCountersAsync(DateTimeOffset cutoffUtc, int batchSize, CancellationToken cancellationToken)
    {
        // ix_rate_limit_counters_window_started_at_utc
        const string sql = """
            DELETE FROM rate_limit_counters
            WHERE counter_key IN (
                SELECT counter_key FROM rate_limit_counters
                WHERE window_started_at_utc < @CutoffUtc
                ORDER BY window_started_at_utc
                LIMIT @BatchSize
                FOR UPDATE SKIP LOCKED
            );
            """;
        return _connection.ExecuteAsync(sql, new { CutoffUtc = cutoffUtc, BatchSize = batchSize }, cancellationToken);
    }
}
