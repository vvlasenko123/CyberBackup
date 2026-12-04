using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;

namespace Infrastructure.Migrations;

/// <summary>
/// Подтверждение адреса почты (CB-20). Все учётные записи, существующие на момент миграции, считаются
/// подтверждёнными; новые создаются с NULL и подтверждаются по ссылке из письма.
/// Индекс по LOWER(email) обслуживает поиск пользователя при входе, регистрации и восстановлении пароля.
/// </summary>
internal sealed class AddEmailConfirmationToUsers_202612012001(IAsyncDbConnection connection) : IDatabaseMigration
{
    internal const string UpSql = """
        ALTER TABLE users ADD COLUMN IF NOT EXISTS email_confirmed_at_utc TIMESTAMPTZ NULL;
        UPDATE users SET email_confirmed_at_utc = COALESCE(created_at, now()) WHERE email_confirmed_at_utc IS NULL;
        CREATE INDEX IF NOT EXISTS ix_users_email_lower ON users (LOWER(email));
        """;

    public string Id => nameof(AddEmailConfirmationToUsers_202612012001);

    public Task MigrateUp(CancellationToken token) => connection.ExecuteAsync(UpSql, null, token);

    public Task MigrateDown(CancellationToken token) => connection.ExecuteAsync("""
        DROP INDEX IF EXISTS ix_users_email_lower;
        ALTER TABLE users DROP COLUMN IF EXISTS email_confirmed_at_utc;
        """, null, token);
}
