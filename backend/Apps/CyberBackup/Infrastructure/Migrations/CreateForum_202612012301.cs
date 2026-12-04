using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;

namespace Infrastructure.Migrations;

/// <summary>
/// CB-17: публичный форум — темы и ответы. Скрытие и удаление мягкие (строки остаются для аудита),
/// кто скрыл и кто удалил хранится без внешнего ключа, чтобы след не пропал вместе с пользователем.
/// Индексы — под каждую выборку ForumRepository (лента тем, «мои», по работе, ответы темы)
/// </summary>
internal sealed class CreateForum_202612012301(IAsyncDbConnection connection) : IDatabaseMigration
{
    public string Id => nameof(CreateForum_202612012301);

    public Task MigrateUp(CancellationToken token) => connection.ExecuteAsync("""
        CREATE TABLE IF NOT EXISTS forum_topics (
            id UUID PRIMARY KEY,
            author_id UUID NOT NULL REFERENCES users (id) ON DELETE CASCADE,
            laboratory_work_id UUID NULL REFERENCES laboratory_works (id) ON DELETE SET NULL,
            title VARCHAR(200) NOT NULL,
            body VARCHAR(5000) NOT NULL,
            accepted_reply_id UUID NULL,
            accepted_by_id UUID NULL,
            created_at_utc TIMESTAMPTZ NOT NULL,
            last_activity_at_utc TIMESTAMPTZ NOT NULL,
            hidden_at_utc TIMESTAMPTZ NULL,
            hidden_by_id UUID NULL,
            deleted_at_utc TIMESTAMPTZ NULL,
            deleted_by_id UUID NULL,
            CONSTRAINT ck_forum_topics_title_length CHECK (char_length(title) BETWEEN 1 AND 200),
            CONSTRAINT ck_forum_topics_body_length CHECK (char_length(body) BETWEEN 1 AND 5000)
        );

        CREATE TABLE IF NOT EXISTS forum_replies (
            id UUID PRIMARY KEY,
            topic_id UUID NOT NULL REFERENCES forum_topics (id) ON DELETE CASCADE,
            author_id UUID NOT NULL REFERENCES users (id) ON DELETE CASCADE,
            body VARCHAR(5000) NOT NULL,
            is_spoiler BOOLEAN NOT NULL DEFAULT FALSE,
            created_at_utc TIMESTAMPTZ NOT NULL,
            hidden_at_utc TIMESTAMPTZ NULL,
            hidden_by_id UUID NULL,
            deleted_at_utc TIMESTAMPTZ NULL,
            deleted_by_id UUID NULL,
            CONSTRAINT ck_forum_replies_body_length CHECK (char_length(body) BETWEEN 1 AND 5000)
        );

        DO $$
        BEGIN
            IF NOT EXISTS (
                SELECT 1 FROM pg_constraint
                WHERE conname = 'fk_forum_topics_accepted_reply' AND conrelid = 'forum_topics'::regclass
            ) THEN
                ALTER TABLE forum_topics
                    ADD CONSTRAINT fk_forum_topics_accepted_reply
                    FOREIGN KEY (accepted_reply_id) REFERENCES forum_replies (id) ON DELETE SET NULL;
            END IF;
        END $$;

        -- Лента тем: свежая активность сверху
        CREATE INDEX IF NOT EXISTS ix_forum_topics_activity
            ON forum_topics (last_activity_at_utc DESC, id DESC) WHERE deleted_at_utc IS NULL;
        -- «Мои темы» и каскадное удаление пользователя
        CREATE INDEX IF NOT EXISTS ix_forum_topics_author_activity
            ON forum_topics (author_id, last_activity_at_utc DESC, id DESC) WHERE deleted_at_utc IS NULL;
        -- Фильтр по лабораторной
        CREATE INDEX IF NOT EXISTS ix_forum_topics_laboratory_activity
            ON forum_topics (laboratory_work_id, last_activity_at_utc DESC, id DESC)
            WHERE deleted_at_utc IS NULL AND laboratory_work_id IS NOT NULL;
        -- Ответы темы по порядку и счётчик ответов
        CREATE INDEX IF NOT EXISTS ix_forum_replies_topic_created
            ON forum_replies (topic_id, created_at_utc, id) WHERE deleted_at_utc IS NULL;
        -- Внешние ключи: удаление пользователя и SET NULL принятого ответа
        CREATE INDEX IF NOT EXISTS ix_forum_replies_author_id ON forum_replies (author_id);
        CREATE INDEX IF NOT EXISTS ix_forum_topics_accepted_reply_id
            ON forum_topics (accepted_reply_id) WHERE accepted_reply_id IS NOT NULL;
        """, null, token);

    public Task MigrateDown(CancellationToken token) => connection.ExecuteAsync("""
        DROP TABLE IF EXISTS forum_replies CASCADE;
        DROP TABLE IF EXISTS forum_topics CASCADE;
        """, null, token);
}
