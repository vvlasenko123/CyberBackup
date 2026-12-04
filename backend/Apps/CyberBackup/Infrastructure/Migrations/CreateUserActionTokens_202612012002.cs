using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;

namespace Infrastructure.Migrations;

/// <summary>
/// Одноразовые токены из писем (CB-20): сброс пароля и подтверждение адреса. Хранится только SHA-256 токена.
/// Уникальный индекс по хэшу — поиск и погашение по ссылке; частичный индекс по (user_id, purpose) —
/// погашение прежних активных токенов при новом запросе; индекс по сроку — фоновая очистка.
/// </summary>
internal sealed class CreateUserActionTokens_202612012002(IAsyncDbConnection connection) : IDatabaseMigration
{
    internal const string UpSql = """
        CREATE TABLE IF NOT EXISTS user_action_tokens (
            id UUID PRIMARY KEY,
            user_id UUID NOT NULL REFERENCES users(id) ON DELETE CASCADE,
            purpose SMALLINT NOT NULL,
            token_hash VARCHAR(64) NOT NULL,
            created_at_utc TIMESTAMPTZ NOT NULL,
            expires_at_utc TIMESTAMPTZ NOT NULL,
            used_at_utc TIMESTAMPTZ NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS ux_user_action_tokens_token_hash ON user_action_tokens(token_hash);
        CREATE INDEX IF NOT EXISTS ix_user_action_tokens_user_purpose_active
            ON user_action_tokens(user_id, purpose) WHERE used_at_utc IS NULL;
        CREATE INDEX IF NOT EXISTS ix_user_action_tokens_expires_at_utc ON user_action_tokens(expires_at_utc);
        """;

    public string Id => nameof(CreateUserActionTokens_202612012002);

    public Task MigrateUp(CancellationToken token) => connection.ExecuteAsync(UpSql, null, token);

    public Task MigrateDown(CancellationToken token) => connection.ExecuteAsync("""
        DROP TABLE IF EXISTS user_action_tokens;
        """, null, token);
}
