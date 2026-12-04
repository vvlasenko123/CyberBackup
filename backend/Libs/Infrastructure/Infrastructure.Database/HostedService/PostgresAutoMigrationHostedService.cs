using Infrastructure.Database.Additional;
using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations;
using Infrastructure.Database.Migrations.Contracts;
using Infrastructure.Database.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Infrastructure.Database.HostedService;

/// <summary>
/// Фоновый сервис применения миграций Postgres, вместо fluent будем определять по контракту
/// </summary>
public sealed class PostgresAutoMigrationHostedService : IHostedService
{
    /// <summary>
    /// Провайдер
    /// </summary>
    private readonly IServiceProvider _serviceProvider;

    /// <summary>
    /// Опции
    /// </summary>
    private readonly IOptions<PostgresOptions> _options;

    /// <summary>
    /// Логгер
    /// </summary>
    private readonly ILogger<PostgresAutoMigrationHostedService> _logger;

    /// <summary>
    /// Соединение с бд
    /// </summary>
    private readonly IAsyncDbConnection _connection;

    /// <summary>
    /// Создатель бд
    /// </summary>
    private readonly PostgresDatabaseCreator _databaseCreator;

    public PostgresAutoMigrationHostedService(
        IServiceProvider serviceProvider,
        IOptions<PostgresOptions> options,
        ILogger<PostgresAutoMigrationHostedService> logger,
        IAsyncDbConnection connection,
        PostgresDatabaseCreator databaseCreator)
    {
        _serviceProvider = serviceProvider;
        _options = options;
        _logger = logger;
        _connection = connection;
        _databaseCreator = databaseCreator;
    }

    /// <summary>
    /// Старт миграций
    /// </summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Проверка существования базы данных");

        await _databaseCreator.CreatedAsync(cancellationToken);

        _logger.LogInformation("База данных готова");

        if (_options.Value.AutoMigration is false)
        {
            _logger.LogInformation("Автоматическое применение миграций отключено");
            return;
        }

        _logger.LogInformation("Начато применение миграций Postgres");

        using var scope = _serviceProvider.CreateScope();

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);

        var migrations = scope.ServiceProvider.GetServices<IDatabaseMigration>().ToList();

        if (migrations.Count == 0)
        {
            _logger.LogInformation("Миграции Postgres не найдены");
            return;
        }

        // Под advisory-блокировкой: при старте нескольких экземпляров миграции применяет один, остальные ждут
        // и пропускают уже применённые
        var applied = await MigrationRunner.ApplyPendingAsync(connection, migrations, _logger, cancellationToken);

        _logger.LogInformation("Применено новых миграций: {AppliedCount}", applied);
        _logger.LogInformation("Применение миграций завершено");
    }

    /// <summary>
    /// Стоп миграциям
    /// </summary>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}