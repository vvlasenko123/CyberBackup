using System.Data;
using Dapper;
using Infrastructure.Database.Migrations.Contracts;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Infrastructure.Database.Migrations;

/// <summary>
/// Применение и откат миграций под общей блокировкой базы. Несколько экземпляров API (или ручной вызов
/// /internal/migrations рядом со стартом) иначе одновременно читают список применённых и выполняют одну миграцию
/// дважды: повторный <c>CREATE TABLE IF NOT EXISTS</c> в гонке падает, а неидемпотентный SQL портит данные
/// </summary>
internal static class MigrationRunner
{
    /// <summary>
    /// Ключ сессионной advisory-блокировки миграций («CBMIGRAT»). Действует в пределах одной базы
    /// </summary>
    internal const long LockKey = 0x4342_4D49_4752_4154;

    /// <summary>
    /// Применить все непримененные миграции по порядку <see cref="MigrationOrdering"/>.
    /// Список применённых читается уже под блокировкой, поэтому экземпляр, дождавшийся её, пропускает
    /// всё, что применил соседний
    /// </summary>
    /// <returns>Сколько миграций применено этим вызовом</returns>
    public static async Task<int> ApplyPendingAsync(
        NpgsqlConnection connection,
        IEnumerable<IDatabaseMigration> registered,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        await using var _ = await AcquireAsync(connection, logger, cancellationToken);

        await connection.ExecuteAsync(new CommandDefinition("""
            CREATE TABLE IF NOT EXISTS public.migrations (
                id TEXT PRIMARY KEY,
                applied_at TIMESTAMPTZ NOT NULL
            );
            """, cancellationToken: cancellationToken));

        var applied = (await connection.QueryAsync<string>(
                new CommandDefinition("SELECT id FROM public.migrations", cancellationToken: cancellationToken)))
            .ToHashSet();

        var count = 0;

        foreach (var migration in MigrationOrdering.Order(registered))
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            if (applied.Contains(migration.Id))
            {
                continue;
            }

            logger?.LogInformation("Применение миграции {MigrationId}", migration.Id);

            await migration.MigrateUp(cancellationToken);

            await connection.ExecuteAsync(new CommandDefinition(
                "INSERT INTO public.migrations (id, applied_at) VALUES (@Id, now())",
                new { migration.Id },
                cancellationToken: cancellationToken));

            count++;
        }

        return count;
    }

    /// <summary>
    /// Откатить последнюю (по <c>applied_at</c>) применённую миграцию
    /// </summary>
    /// <returns>Id откаченной миграции или <c>null</c>, если откатывать нечего</returns>
    public static async Task<string?> RollbackLatestAsync(
        NpgsqlConnection connection,
        IEnumerable<IDatabaseMigration> registered,
        CancellationToken cancellationToken)
    {
        await using var _ = await AcquireAsync(connection, null, cancellationToken);

        var latest = await connection.QueryFirstOrDefaultAsync<string>(new CommandDefinition(
            "SELECT id FROM public.migrations ORDER BY applied_at DESC LIMIT 1",
            cancellationToken: cancellationToken));

        if (latest is null)
        {
            return null;
        }

        var migration = registered.FirstOrDefault(x => x.Id == latest)
                        ?? throw new InvalidOperationException($"Миграция {latest} не найдена");

        await migration.MigrateDown(cancellationToken);

        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM public.migrations WHERE id = @Id",
            new { Id = latest },
            cancellationToken: cancellationToken));

        return latest;
    }

    /// <summary>
    /// Взять сессионную блокировку миграций на этом соединении. Ждёт без таймаута команды: соседний экземпляр
    /// может применять длинную миграцию; ожидание прерывается токеном отмены (остановка приложения)
    /// </summary>
    internal static async Task<IAsyncDisposable> AcquireAsync(
        NpgsqlConnection connection,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        var acquired = await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            "SELECT pg_try_advisory_lock(@Key)", new { Key = LockKey }, cancellationToken: cancellationToken));

        if (!acquired)
        {
            logger?.LogInformation("Миграции применяет другой экземпляр, ожидание блокировки");

            await connection.ExecuteAsync(new CommandDefinition(
                "SELECT pg_advisory_lock(@Key)", new { Key = LockKey }, commandTimeout: 0, cancellationToken: cancellationToken));
        }

        return new Lease(connection);
    }

    /// <summary>
    /// Снимает блокировку явно: соединение возвращается в пул, и сессия с блокировкой иначе пережила бы вызов
    /// </summary>
    private sealed class Lease(NpgsqlConnection connection) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            if (connection.State != ConnectionState.Open)
            {
                return;
            }

            await connection.ExecuteAsync(new CommandDefinition(
                "SELECT pg_advisory_unlock(@Key)", new { Key = LockKey }, cancellationToken: CancellationToken.None));
        }
    }
}
