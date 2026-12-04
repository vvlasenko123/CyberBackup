using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Aggregate;
using Infrastructure.Database.Migrations.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Infrastructure.Database.Migrations.Repository;

/// <summary>
/// Репозиторий для работы с миграциями
/// </summary>
public sealed class MigrationRepository : IMigrationRepository
{
    /// <summary>
    /// Соединение с базой данных
    /// </summary>
    private readonly IAsyncDbConnection _connection;

    /// <summary>
    /// Провайдер сервисов
    /// </summary>
    private readonly IServiceProvider _serviceProvider;

    public MigrationRepository(
        IAsyncDbConnection connection,
        IServiceProvider serviceProvider)
    {
        _connection = connection;
        _serviceProvider = serviceProvider;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<Migration>> GetAllMigrations(CancellationToken cancellationToken)
    {
        const string sql = """
                               SELECT 
                                   id AS "Id",
                                   applied_at AS "AppliedAt"
                               FROM migrations
                               ORDER BY applied_at
                           """;

        return await _connection.QueryAsync<Migration>(sql, null, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Migration?> GetLatestAsync(CancellationToken cancellationToken)
    {
        const string sql = """
                               SELECT 
                                   id AS Id,
                                   applied_at AS AppliedAt
                               FROM migrations
                               ORDER BY applied_at DESC
                               LIMIT 1
                           """;

        return await _connection.QueryFirstOrDefaultAsync<Migration>(
            sql,
            null,
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task DeleteAsync(string id, CancellationToken cancellationToken)
    {
        const string sql = """
            DELETE FROM migrations
            WHERE id = @Id
        """;

        await _connection.ExecuteAsync(sql, new { Id = id }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task MigrateUpAsync(CancellationToken cancellationToken)
    {
        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);

        await MigrationRunner.ApplyPendingAsync(
            connection,
            _serviceProvider.GetServices<IDatabaseMigration>(),
            null,
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task MigrateDownAsync(CancellationToken cancellationToken)
    {
        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);

        await MigrationRunner.RollbackLatestAsync(
            connection,
            _serviceProvider.GetServices<IDatabaseMigration>(),
            cancellationToken);
    }
}
