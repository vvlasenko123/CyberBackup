using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;

namespace Infrastructure.Migrations;

/// <summary>
/// Перенос работ в новый период и архив (CB-21): ссылка копии на источник, отметка архива, частичные индексы
/// под списки без архива и удалённых, архив преподавателя, поиск копий источника, и журнал операций копирования
/// для идемпотентности по заголовку <c>Idempotency-Key</c>. Старые работы остаются активными (архив пуст)
/// </summary>
internal sealed class AddLaboratoryCopyAndArchive_202612022101(IAsyncDbConnection connection) : IDatabaseMigration
{
    public string Id => nameof(AddLaboratoryCopyAndArchive_202612022101);

    public Task MigrateUp(CancellationToken token) => connection.ExecuteAsync("""
        ALTER TABLE laboratory_works
            ADD COLUMN IF NOT EXISTS archived_at_utc TIMESTAMPTZ NULL,
            ADD COLUMN IF NOT EXISTS source_laboratory_id UUID NULL REFERENCES laboratory_works (id) ON DELETE SET NULL;

        DO $$
        BEGIN
            IF NOT EXISTS (
                SELECT 1 FROM pg_constraint
                WHERE conname = 'ck_laboratory_works_source_not_self'
                  AND conrelid = 'laboratory_works'::regclass
            ) THEN
                ALTER TABLE laboratory_works
                    ADD CONSTRAINT ck_laboratory_works_source_not_self
                    CHECK (source_laboratory_id IS NULL OR source_laboratory_id <> id);
            END IF;
        END $$;

        -- Активные работы автора: список преподавателя, выбор работ блока для массового копирования
        CREATE INDEX IF NOT EXISTS ix_laboratory_works_active_teacher_order
            ON laboratory_works (created_by_teacher_id, sort_order, title)
            WHERE delete_date_utc IS NULL AND archived_at_utc IS NULL;

        -- Активные работы целиком: список администратора и список студента (is_published — поверх предиката)
        CREATE INDEX IF NOT EXISTS ix_laboratory_works_active_order
            ON laboratory_works (sort_order, title)
            WHERE delete_date_utc IS NULL AND archived_at_utc IS NULL;

        -- Фильтр «Архив» у преподавателя
        CREATE INDEX IF NOT EXISTS ix_laboratory_works_archived_teacher
            ON laboratory_works (created_by_teacher_id, archived_at_utc DESC)
            WHERE delete_date_utc IS NULL AND archived_at_utc IS NOT NULL;

        -- Копии источника и ON DELETE SET NULL без полного просмотра таблицы
        CREATE INDEX IF NOT EXISTS ix_laboratory_works_source_laboratory_id
            ON laboratory_works (source_laboratory_id)
            WHERE source_laboratory_id IS NOT NULL;

        -- Проверка «есть ли у работы попытки или открытые подсказки» перед удалением (и каскад при удалении)
        CREATE INDEX IF NOT EXISTS ix_laboratory_flag_attempts_laboratory_work_id
            ON laboratory_flag_attempts (laboratory_work_id);
        CREATE INDEX IF NOT EXISTS ix_student_laboratory_hints_laboratory_work_id
            ON student_laboratory_hints (laboratory_work_id);

        -- Студенты выбранных групп для уведомлений об опубликованных копиях (то же имя и состав, что в CB-22)
        CREATE INDEX IF NOT EXISTS ix_user_groups_group_id_user_id
            ON user_groups (group_id, user_id);

        CREATE TABLE IF NOT EXISTS laboratory_copy_operations (
            user_id UUID NOT NULL REFERENCES users (id) ON DELETE CASCADE,
            idempotency_key VARCHAR(64) NOT NULL,
            request_hash CHAR(64) NOT NULL,
            response_json JSONB NOT NULL,
            created_at_utc TIMESTAMPTZ NOT NULL,
            PRIMARY KEY (user_id, idempotency_key)
        );

        CREATE INDEX IF NOT EXISTS ix_laboratory_copy_operations_created_at_utc
            ON laboratory_copy_operations (created_at_utc);
        """, null, token);

    // ix_user_groups_group_id_user_id не удаляется: тот же индекс создаёт миграция аналитики CB-22
    public Task MigrateDown(CancellationToken token) => connection.ExecuteAsync("""
        DROP TABLE IF EXISTS laboratory_copy_operations;
        DROP INDEX IF EXISTS ix_student_laboratory_hints_laboratory_work_id;
        DROP INDEX IF EXISTS ix_laboratory_flag_attempts_laboratory_work_id;
        DROP INDEX IF EXISTS ix_laboratory_works_source_laboratory_id;
        DROP INDEX IF EXISTS ix_laboratory_works_archived_teacher;
        DROP INDEX IF EXISTS ix_laboratory_works_active_order;
        DROP INDEX IF EXISTS ix_laboratory_works_active_teacher_order;
        ALTER TABLE laboratory_works DROP CONSTRAINT IF EXISTS ck_laboratory_works_source_not_self;
        ALTER TABLE laboratory_works
            DROP COLUMN IF EXISTS source_laboratory_id,
            DROP COLUMN IF EXISTS archived_at_utc;
        """, null, token);
}
