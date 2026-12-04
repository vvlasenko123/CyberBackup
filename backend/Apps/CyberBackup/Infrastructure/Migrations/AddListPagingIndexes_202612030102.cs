using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;

namespace Infrastructure.Migrations;

/// <summary>
/// Индексы под постраничные списки (EXTRA-PERF): страница пользователей в порядке списка администратора, студенты
/// без группы по ФИО, группы по названию, вопросы студента по дате. Каждая страница
/// читается по индексу в нужном порядке и останавливается на LIMIT, без сортировки всей таблицы
/// </summary>
internal sealed class AddListPagingIndexes_202612030102(IAsyncDbConnection connection) : IDatabaseMigration
{
    internal const string UpSql = """
        CREATE INDEX IF NOT EXISTS ix_users_role_created_at ON users (role DESC, created_at DESC, id);
        CREATE INDEX IF NOT EXISTS ix_users_students_full_name ON users (full_name, id) WHERE role = 0;
        CREATE INDEX IF NOT EXISTS ix_groups_name_id ON groups (name, id);
        CREATE INDEX IF NOT EXISTS ix_questions_student_created ON questions (student_id, created_at_utc DESC, id DESC);
        """;

    internal const string DownSql = """
        DROP INDEX IF EXISTS ix_questions_student_created;
        DROP INDEX IF EXISTS ix_groups_name_id;
        DROP INDEX IF EXISTS ix_users_students_full_name;
        DROP INDEX IF EXISTS ix_users_role_created_at;
        """;

    public string Id => nameof(AddListPagingIndexes_202612030102);

    public Task MigrateUp(CancellationToken token) => connection.ExecuteAsync(UpSql, null, token);

    public Task MigrateDown(CancellationToken token) => connection.ExecuteAsync(DownSql, null, token);
}
