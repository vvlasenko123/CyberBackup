using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;

namespace Infrastructure.Migrations;

/// <summary>
/// Индекс для лимита попыток сдачи флага: неверные попытки студента по работе в скользящем окне
/// </summary>
internal sealed class AddFlagAttemptWindowIndex_202611301901(IAsyncDbConnection connection) : IDatabaseMigration
{
    public string Id => nameof(AddFlagAttemptWindowIndex_202611301901);

    public Task MigrateUp(CancellationToken token) => connection.ExecuteAsync("""
        CREATE INDEX IF NOT EXISTS ix_laboratory_flag_attempts_failed_student_work_date
            ON laboratory_flag_attempts (student_id, laboratory_work_id, create_date_utc DESC)
            WHERE NOT is_correct;
        """, null, token);

    public Task MigrateDown(CancellationToken token) => connection.ExecuteAsync("""
        DROP INDEX IF EXISTS ix_laboratory_flag_attempts_failed_student_work_date;
        """, null, token);
}
