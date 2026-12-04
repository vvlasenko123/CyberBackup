using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;

namespace Infrastructure.Migrations;

/// <summary>
/// Индексы по замерам backend/Tests/Performance.Checks (EXTRA-PERF). Последние 50 уведомлений пользователя
/// читались обратным проходом по ix_notifications_created_at_utc с отбрасыванием чужих строк (тысячи на запрос,
/// растёт с общим числом уведомлений); составной индекс отдаёт ровно 50 строк. Очередь отчётов преподавателя
/// по статусу пересекала две битовые карты (работа и статус — все отчёты со статусом во всей системе);
/// составной индекс находит отчёты нужных работ с нужным статусом одним проходом
/// </summary>
internal sealed class AddNotificationAndReportQueueIndexes_202612030103(IAsyncDbConnection connection) : IDatabaseMigration
{
    internal const string UpSql = """
        CREATE INDEX IF NOT EXISTS ix_notifications_user_created ON notifications (user_id, created_at_utc DESC);
        CREATE INDEX IF NOT EXISTS ix_laboratory_reports_work_status ON laboratory_reports (laboratory_work_id, status);
        """;

    internal const string DownSql = """
        DROP INDEX IF EXISTS ix_laboratory_reports_work_status;
        DROP INDEX IF EXISTS ix_notifications_user_created;
        """;

    public string Id => nameof(AddNotificationAndReportQueueIndexes_202612030103);

    public Task MigrateUp(CancellationToken token) => connection.ExecuteAsync(UpSql, null, token);

    public Task MigrateDown(CancellationToken token) => connection.ExecuteAsync(DownSql, null, token);
}
