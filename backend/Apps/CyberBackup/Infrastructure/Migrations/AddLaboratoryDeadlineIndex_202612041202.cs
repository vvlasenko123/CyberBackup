using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;

namespace Infrastructure.Migrations;

/// <summary>
/// Сроки работ в календаре (С11, макет m14): окно по <c>deadline_at_utc</c> читается частичным индексом только по
/// живым работам со сроком, без прохода по всей таблице работ
/// </summary>
internal sealed class AddLaboratoryDeadlineIndex_202612041202(IAsyncDbConnection connection) : IDatabaseMigration
{
    internal const string UpSql = """
        CREATE INDEX IF NOT EXISTS ix_laboratory_works_deadline ON laboratory_works (deadline_at_utc, id)
            WHERE deadline_at_utc IS NOT NULL AND delete_date_utc IS NULL AND archived_at_utc IS NULL;
        """;

    internal const string DownSql = "DROP INDEX IF EXISTS ix_laboratory_works_deadline;";

    public string Id => nameof(AddLaboratoryDeadlineIndex_202612041202);

    public Task MigrateUp(CancellationToken token) => connection.ExecuteAsync(UpSql, null, token);

    public Task MigrateDown(CancellationToken token) => connection.ExecuteAsync(DownSql, null, token);
}
