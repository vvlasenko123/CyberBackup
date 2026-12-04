using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;

namespace Infrastructure.Migrations;

/// <summary>
/// Счётчики частоты запросов в фиксированном окне (CB-20: восстановление пароля по адресу и IP, повторная отправка
/// подтверждения). Ключ — SHA-256, адреса и IP в открытом виде не хранятся. Общие для всех экземпляров API.
/// </summary>
internal sealed class CreateRateLimitCounters_202612012004(IAsyncDbConnection connection) : IDatabaseMigration
{
    internal const string UpSql = """
        CREATE TABLE IF NOT EXISTS rate_limit_counters (
            counter_key VARCHAR(64) PRIMARY KEY,
            window_started_at_utc TIMESTAMPTZ NOT NULL,
            hit_count INT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_rate_limit_counters_window_started_at_utc
            ON rate_limit_counters(window_started_at_utc);
        """;

    public string Id => nameof(CreateRateLimitCounters_202612012004);

    public Task MigrateUp(CancellationToken token) => connection.ExecuteAsync(UpSql, null, token);

    public Task MigrateDown(CancellationToken token) => connection.ExecuteAsync("""
        DROP TABLE IF EXISTS rate_limit_counters;
        """, null, token);
}
