using Dapper;
using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;

namespace Infrastructure.Migrations;

/// <summary>
/// Членство в группе уникально (EXTRA). У user_groups не было ключа, а <c>ON CONFLICT DO NOTHING</c> в
/// <c>GroupRepository</c> без уникального индекса ничего не ловит: параллельное добавление оставляло дубли,
/// и ведомость умножала баллы и число сданных работ на число одинаковых строк. Дубли — полностью одинаковые пары
/// (в таблице только две колонки), поэтому лишние копии удаляются без потери данных. Таблица блокируется на запись
/// до создания индекса, чтобы новый дубль не появился между чисткой и индексом. Неуникальный
/// <c>ix_user_groups_user_id_group_id</c> с теми же колонками больше не нужен
/// </summary>
internal sealed class AddUserGroupsUniqueMembership_202612030101(IAsyncDbConnection connection) : IDatabaseMigration
{
    internal const string UpSql = """
        LOCK TABLE user_groups IN SHARE ROW EXCLUSIVE MODE;
        DELETE FROM user_groups a
        USING user_groups b
        WHERE a.user_id = b.user_id AND a.group_id = b.group_id AND a.ctid > b.ctid;
        CREATE UNIQUE INDEX IF NOT EXISTS ux_user_groups_user_id_group_id ON user_groups (user_id, group_id);
        DROP INDEX IF EXISTS ix_user_groups_user_id_group_id;
        """;

    internal const string DownSql = """
        CREATE INDEX IF NOT EXISTS ix_user_groups_user_id_group_id ON user_groups (user_id, group_id);
        DROP INDEX IF EXISTS ux_user_groups_user_id_group_id;
        """;

    public string Id => nameof(AddUserGroupsUniqueMembership_202612030101);

    public async Task MigrateUp(CancellationToken token)
    {
        await using var db = await connection.CreateConnectionAsync(token);
        await using var transaction = await db.BeginTransactionAsync(token);
        await db.ExecuteAsync(new CommandDefinition(UpSql, transaction: transaction, cancellationToken: token));
        await transaction.CommitAsync(token);
    }

    public Task MigrateDown(CancellationToken token) => connection.ExecuteAsync(DownSql, null, token);
}
