using Domain.Repositories;
using Infrastructure.Database.Connection.Contracts;

namespace Infrastructure.Repositories;

/// <inheritdoc />
public sealed class RateLimitCounterRepository : IRateLimitCounterRepository
{
    private readonly IAsyncDbConnection _connection;

    public RateLimitCounterRepository(IAsyncDbConnection connection)
    {
        _connection = connection;
    }

    /// <inheritdoc />
    public async Task<RateLimitCounter> HitAsync(string key, DateTimeOffset nowUtc, TimeSpan window,
        CancellationToken cancellationToken)
    {
        // Первичный ключ counter_key; INSERT … ON CONFLICT атомарен при параллельных запросах
        const string sql = """
            INSERT INTO rate_limit_counters AS c (counter_key, window_started_at_utc, hit_count)
            VALUES (@Key, @NowUtc, 1)
            ON CONFLICT (counter_key) DO UPDATE SET
                hit_count = CASE WHEN c.window_started_at_utc <= @WindowStartUtc THEN 1 ELSE c.hit_count + 1 END,
                window_started_at_utc = CASE WHEN c.window_started_at_utc <= @WindowStartUtc
                    THEN @NowUtc ELSE c.window_started_at_utc END
            RETURNING hit_count AS "Count", window_started_at_utc AS "WindowStartedAtUtc";
            """;

        var row = await _connection.QueryFirstOrDefaultAsync<CounterRow>(sql,
            new { Key = key, NowUtc = nowUtc, WindowStartUtc = nowUtc - window }, cancellationToken);

        return new RateLimitCounter(row!.Count, row.WindowStartedAtUtc);
    }

    private sealed class CounterRow
    {
        public int Count { get; init; }
        public DateTimeOffset WindowStartedAtUtc { get; init; }
    }
}
