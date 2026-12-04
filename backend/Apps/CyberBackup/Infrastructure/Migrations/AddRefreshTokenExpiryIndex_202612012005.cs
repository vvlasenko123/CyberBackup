using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;

namespace Infrastructure.Migrations;

/// <summary>
/// Индекс по сроку refresh-токенов: фоновая очистка удаляет истёкшие пачками, не просматривая всю таблицу
/// </summary>
internal sealed class AddRefreshTokenExpiryIndex_202612012005(IAsyncDbConnection connection) : IDatabaseMigration
{
    internal const string UpSql = """
        CREATE INDEX IF NOT EXISTS ix_refresh_tokens_expires_at_utc ON refresh_tokens(expires_at_utc);
        """;

    public string Id => nameof(AddRefreshTokenExpiryIndex_202612012005);

    public Task MigrateUp(CancellationToken token) => connection.ExecuteAsync(UpSql, null, token);

    public Task MigrateDown(CancellationToken token) => connection.ExecuteAsync("""
        DROP INDEX IF EXISTS ix_refresh_tokens_expires_at_utc;
        """, null, token);
}
