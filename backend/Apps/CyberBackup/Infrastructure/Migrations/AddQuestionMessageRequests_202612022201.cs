using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;

namespace Infrastructure.Migrations;

/// <summary>
/// Ключи идемпотентности сообщений переписки (заголовок Idempotency-Key): повтор той же отправки
/// не создаёт второе сообщение. Ключ уникален для автора; записи старше суток удаляются при следующей отправке автора.
/// </summary>
internal sealed class AddQuestionMessageRequests_202612022201(IAsyncDbConnection connection) : IDatabaseMigration
{
    public string Id => nameof(AddQuestionMessageRequests_202612022201);

    public Task MigrateUp(CancellationToken token) => connection.ExecuteAsync("""
        CREATE TABLE IF NOT EXISTS question_message_requests (
            author_id UUID NOT NULL,
            idempotency_key VARCHAR(64) NOT NULL,
            reply_id UUID NOT NULL,
            created_at_utc TIMESTAMPTZ NOT NULL,
            PRIMARY KEY (author_id, idempotency_key)
        );
        """, null, token);

    public Task MigrateDown(CancellationToken token) => connection.ExecuteAsync("""
        DROP TABLE IF EXISTS question_message_requests;
        """, null, token);
}
