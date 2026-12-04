using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;

namespace Infrastructure.Migrations;

/// <summary>
/// CB-17: поиск тем форума по заголовку (ILIKE '%…%') через триграммный GIN-индекс.
/// pg_trgm входит в postgres:16-alpine и доверенный (trusted) с PostgreSQL 13, но если расширение
/// создать нельзя (нет прав или модуля), миграция не падает: поиск работает без индекса,
/// а выдача остаётся ограниченной страницей. fastupdate выключен: тем пишут мало, а без списка ожидания
/// поиск не просматривает его целиком и планировщик стабильно выбирает индекс
/// </summary>
internal sealed class AddForumTitleSearchIndex_202612012302(IAsyncDbConnection connection) : IDatabaseMigration
{
    public string Id => nameof(AddForumTitleSearchIndex_202612012302);

    public Task MigrateUp(CancellationToken token) => connection.ExecuteAsync("""
        DO $$
        DECLARE
            trgm_schema TEXT;
        BEGIN
            BEGIN
                CREATE EXTENSION IF NOT EXISTS pg_trgm;
            EXCEPTION WHEN OTHERS THEN
                RAISE NOTICE 'pg_trgm is unavailable (%), forum title search runs without an index', SQLERRM;
            END;

            SELECT n.nspname INTO trgm_schema
            FROM pg_extension e JOIN pg_namespace n ON n.oid = e.extnamespace
            WHERE e.extname = 'pg_trgm';

            IF trgm_schema IS NOT NULL THEN
                EXECUTE format(
                    'CREATE INDEX IF NOT EXISTS ix_forum_topics_title_trgm ON forum_topics USING gin (title %I.gin_trgm_ops) WITH (fastupdate = off) WHERE deleted_at_utc IS NULL',
                    trgm_schema);
            END IF;
        END $$;
        """, null, token);

    // Расширение общее для базы и может использоваться не только форумом — снимаем только индекс
    public Task MigrateDown(CancellationToken token) =>
        connection.ExecuteAsync("DROP INDEX IF EXISTS ix_forum_topics_title_trgm;", null, token);
}
