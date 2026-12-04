using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;

namespace Infrastructure.Migrations;

/// <summary>
/// Добавляет в пользователей поле «О себе» (до 300 символов, необязательное)
/// </summary>
internal sealed class AddAboutToUsers_202611300015(IAsyncDbConnection connection) : IDatabaseMigration
{
    public string Id => nameof(AddAboutToUsers_202611300015);

    public Task MigrateUp(CancellationToken token) => connection.ExecuteAsync("""
        ALTER TABLE users ADD COLUMN IF NOT EXISTS about VARCHAR(300) NULL;
        """, null, token);

    public Task MigrateDown(CancellationToken token) => connection.ExecuteAsync("""
        ALTER TABLE users DROP COLUMN IF EXISTS about;
        """, null, token);
}
