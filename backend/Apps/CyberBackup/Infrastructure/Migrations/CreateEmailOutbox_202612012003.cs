using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;

namespace Infrastructure.Migrations;

/// <summary>
/// Очередь исходящих писем (CB-20). Письмо ставится в очередь в запросе пользователя, отправляет его фоновый обработчик.
/// Частичный индекс по next_attempt_at_utc обслуживает выборку готовых к отправке писем (pending и просроченная аренда
/// processing), индекс по created_at_utc для завершённых — очистку истории.
/// </summary>
internal sealed class CreateEmailOutbox_202612012003(IAsyncDbConnection connection) : IDatabaseMigration
{
    internal const string UpSql = """
        CREATE TABLE IF NOT EXISTS email_outbox (
            id UUID PRIMARY KEY,
            kind VARCHAR(32) NOT NULL,
            recipient VARCHAR(255) NOT NULL,
            subject VARCHAR(255) NOT NULL,
            html_body TEXT NOT NULL,
            text_body TEXT NOT NULL,
            status VARCHAR(16) NOT NULL DEFAULT 'pending',
            attempts INT NOT NULL DEFAULT 0,
            next_attempt_at_utc TIMESTAMPTZ NOT NULL,
            lease_id UUID NULL,
            created_at_utc TIMESTAMPTZ NOT NULL,
            expires_at_utc TIMESTAMPTZ NULL,
            sent_at_utc TIMESTAMPTZ NULL,
            last_error VARCHAR(200) NULL,
            CONSTRAINT ck_email_outbox_status CHECK (status IN ('pending', 'processing', 'sent', 'failed'))
        );
        CREATE INDEX IF NOT EXISTS ix_email_outbox_due
            ON email_outbox(next_attempt_at_utc) WHERE status IN ('pending', 'processing');
        CREATE INDEX IF NOT EXISTS ix_email_outbox_finished
            ON email_outbox(created_at_utc) WHERE status IN ('sent', 'failed');
        """;

    public string Id => nameof(CreateEmailOutbox_202612012003);

    public Task MigrateUp(CancellationToken token) => connection.ExecuteAsync(UpSql, null, token);

    public Task MigrateDown(CancellationToken token) => connection.ExecuteAsync("""
        DROP TABLE IF EXISTS email_outbox;
        """, null, token);
}
