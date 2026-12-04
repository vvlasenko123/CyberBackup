using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;

namespace Infrastructure.Migrations;

/// <summary>
/// Индексы аналитики группы (CB-22). Студенты выбранной группы читаются по group_id: существующий
/// ix_user_groups_user_id_group_id начинается с user_id и под такой поиск не подходит. Посещаемость и допуск
/// студентов группы читаются из покрывающего индекса без обращения к таблице (index-only scan).
/// </summary>
internal sealed class AddGroupAnalyticsIndexes_202612012201(IAsyncDbConnection connection) : IDatabaseMigration
{
    public string Id => nameof(AddGroupAnalyticsIndexes_202612012201);

    public Task MigrateUp(CancellationToken token) => connection.ExecuteAsync("""
        CREATE INDEX IF NOT EXISTS ix_user_groups_group_id_user_id
            ON user_groups (group_id, user_id);
        CREATE INDEX IF NOT EXISTS ix_student_gradebook_records_student_attendance
            ON student_gradebook_records (student_id) INCLUDE (lessons_attended, total_lessons, is_exam_allowed);
        """, null, token);

    public Task MigrateDown(CancellationToken token) => connection.ExecuteAsync("""
        DROP INDEX IF EXISTS ix_student_gradebook_records_student_attendance;
        DROP INDEX IF EXISTS ix_user_groups_group_id_user_id;
        """, null, token);
}
