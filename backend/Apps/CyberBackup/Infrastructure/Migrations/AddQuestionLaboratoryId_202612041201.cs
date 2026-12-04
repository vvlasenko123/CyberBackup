using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;

namespace Infrastructure.Migrations;

/// <summary>
/// Вопрос ссылается на работу по идентификатору (С10, макет m15), а не только по названию: названия повторяются
/// после копирования в новый период и меняются при правке. Старые вопросы получают <c>laboratory_id</c>, только
/// если название однозначно совпадает с одной работой, доступной группам автора вопроса; иначе остаётся одно
/// название, как раньше. <c>laboratory_title</c> сохраняется для старых клиентов и как подпись удалённой работы
/// </summary>
internal sealed class AddQuestionLaboratoryId_202612041201(IAsyncDbConnection connection) : IDatabaseMigration
{
    internal const string UpSql = """
        ALTER TABLE questions
            ADD COLUMN IF NOT EXISTS laboratory_id UUID NULL REFERENCES laboratory_works (id) ON DELETE SET NULL;

        WITH candidates AS (
            SELECT q.id AS question_id, lw.id AS laboratory_id
            FROM questions q
            JOIN laboratory_works lw ON LOWER(lw.title) = LOWER(q.laboratory_title) AND lw.delete_date_utc IS NULL
            WHERE q.laboratory_id IS NULL
              AND q.laboratory_title IS NOT NULL
              AND (NOT lw.restrict_to_groups OR EXISTS (
                  SELECT 1 FROM laboratory_groups lg JOIN user_groups ug ON ug.group_id = lg.group_id
                  WHERE lg.laboratory_work_id = lw.id AND ug.user_id = q.student_id
              ))
        ), unique_match AS (
            SELECT question_id, MIN(laboratory_id::text)::uuid AS laboratory_id
            FROM candidates
            GROUP BY question_id
            HAVING COUNT(*) = 1
        )
        UPDATE questions q
        SET laboratory_id = m.laboratory_id
        FROM unique_match m
        WHERE q.id = m.question_id;

        CREATE INDEX IF NOT EXISTS ix_questions_laboratory_id
            ON questions (laboratory_id, created_at_utc DESC) WHERE laboratory_id IS NOT NULL;
        """;

    internal const string DownSql = """
        DROP INDEX IF EXISTS ix_questions_laboratory_id;
        ALTER TABLE questions DROP COLUMN IF EXISTS laboratory_id;
        """;

    public string Id => nameof(AddQuestionLaboratoryId_202612041201);

    public Task MigrateUp(CancellationToken token) => connection.ExecuteAsync(UpSql, null, token);

    public Task MigrateDown(CancellationToken token) => connection.ExecuteAsync(DownSql, null, token);
}
