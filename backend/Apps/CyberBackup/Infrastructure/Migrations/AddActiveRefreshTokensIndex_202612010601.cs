using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;

namespace Infrastructure.Migrations;

/// <summary>
/// Частичный индекс активных refresh-токенов пользователя. С ротацией у пользователя копится история
/// отозванных токенов, а массовый отзыв (смена пароля, блокировка, reuse detection) трогает только активные.
/// </summary>
internal sealed class AddActiveRefreshTokensIndex_202612010601(IAsyncDbConnection connection) : IDatabaseMigration
{
    public string Id => nameof(AddActiveRefreshTokensIndex_202612010601);

    public Task MigrateUp(CancellationToken token) => connection.ExecuteAsync("""
        CREATE INDEX IF NOT EXISTS ix_refresh_tokens_user_id_active
            ON refresh_tokens(user_id) WHERE revoked_at_utc IS NULL;
        """, null, token);

    public Task MigrateDown(CancellationToken token) => connection.ExecuteAsync("""
        DROP INDEX IF EXISTS ix_refresh_tokens_user_id_active;
        """, null, token);
}
