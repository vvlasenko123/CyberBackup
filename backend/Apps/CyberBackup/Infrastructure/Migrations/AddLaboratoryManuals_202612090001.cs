using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;

namespace Infrastructure.Migrations;

/// <summary>
/// Методичка к лабораторной работе (встреча 04.12.2026): один необязательный файл на работу. Копия на новый период
/// получает строку с тем же объектом в хранилище; объект удаляется, только когда на него не ссылается ни одна работа
/// </summary>
internal sealed class AddLaboratoryManuals_202612090001(IAsyncDbConnection connection) : IDatabaseMigration
{
    internal const string UpSql = """
        CREATE TABLE IF NOT EXISTS laboratory_manuals (
            laboratory_work_id UUID PRIMARY KEY REFERENCES laboratory_works (id) ON DELETE CASCADE,
            id UUID NOT NULL,
            storage_path TEXT NOT NULL,
            file_name VARCHAR(255) NOT NULL,
            content_type VARCHAR(255) NOT NULL,
            size_bytes BIGINT NOT NULL CHECK (size_bytes > 0),
            uploaded_at_utc TIMESTAMPTZ NOT NULL,
            uploaded_by UUID NULL
        );

        CREATE INDEX IF NOT EXISTS ix_laboratory_manuals_storage_path ON laboratory_manuals (storage_path);
        """;

    internal const string DownSql = """
        DROP TABLE IF EXISTS laboratory_manuals;
        """;

    public string Id => nameof(AddLaboratoryManuals_202612090001);

    public Task MigrateUp(CancellationToken token) => connection.ExecuteAsync(UpSql, null, token);

    public Task MigrateDown(CancellationToken token) => connection.ExecuteAsync(DownSql, null, token);
}
