using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;

namespace Infrastructure.Migrations;

/// <summary>
/// Персональные флаги (CB-18): режим флага работы (все существующие работы — общий флаг, 0), шаблон,
/// зашифрованный секрет и отметка «сдан чужой флаг» у попытки с индексами под выборки преподавателя
/// </summary>
internal sealed class AddPersonalFlags_202612011801(IAsyncDbConnection connection) : IDatabaseMigration
{
    public string Id => nameof(AddPersonalFlags_202612011801);

    public Task MigrateUp(CancellationToken token) => connection.ExecuteAsync("""
        ALTER TABLE laboratory_works
            ADD COLUMN IF NOT EXISTS flag_mode INTEGER NOT NULL DEFAULT 0,
            ADD COLUMN IF NOT EXISTS flag_template VARCHAR(100) NULL,
            ADD COLUMN IF NOT EXISTS flag_secret_encrypted TEXT NULL;

        DO $$
        BEGIN
            IF NOT EXISTS (
                SELECT 1 FROM pg_constraint
                WHERE conname = 'ck_laboratory_works_flag_mode'
                  AND conrelid = 'laboratory_works'::regclass
            ) THEN
                ALTER TABLE laboratory_works
                    ADD CONSTRAINT ck_laboratory_works_flag_mode CHECK (flag_mode IN (0, 1));
            END IF;
        END $$;

        ALTER TABLE laboratory_flag_attempts
            ADD COLUMN IF NOT EXISTS foreign_flag_owner_id UUID NULL REFERENCES users (id) ON DELETE SET NULL;

        CREATE INDEX IF NOT EXISTS ix_laboratory_flag_attempts_foreign_work_date
            ON laboratory_flag_attempts (laboratory_work_id, create_date_utc DESC)
            WHERE foreign_flag_owner_id IS NOT NULL;

        CREATE INDEX IF NOT EXISTS ix_laboratory_flag_attempts_foreign_student_work_date
            ON laboratory_flag_attempts (student_id, laboratory_work_id, create_date_utc DESC)
            WHERE foreign_flag_owner_id IS NOT NULL;

        CREATE INDEX IF NOT EXISTS ix_laboratory_flag_attempts_foreign_owner
            ON laboratory_flag_attempts (foreign_flag_owner_id)
            WHERE foreign_flag_owner_id IS NOT NULL;
        """, null, token);

    public Task MigrateDown(CancellationToken token) => connection.ExecuteAsync("""
        DROP INDEX IF EXISTS ix_laboratory_flag_attempts_foreign_owner;
        DROP INDEX IF EXISTS ix_laboratory_flag_attempts_foreign_student_work_date;
        DROP INDEX IF EXISTS ix_laboratory_flag_attempts_foreign_work_date;
        ALTER TABLE laboratory_flag_attempts DROP COLUMN IF EXISTS foreign_flag_owner_id;
        ALTER TABLE laboratory_works DROP CONSTRAINT IF EXISTS ck_laboratory_works_flag_mode;
        ALTER TABLE laboratory_works
            DROP COLUMN IF EXISTS flag_secret_encrypted,
            DROP COLUMN IF EXISTS flag_template,
            DROP COLUMN IF EXISTS flag_mode;
        """, null, token);
}
