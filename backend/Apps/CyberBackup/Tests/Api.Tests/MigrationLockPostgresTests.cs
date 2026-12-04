using Api.Tests.Support;
using Application.Abstractions.Services.Auth.Contracts;
using Dapper;
using Domain.Repositories;
using Infrastructure;
using Infrastructure.Repositories;
using Infrastructure.Seeds;
using Infrastructure.Database.Additional;
using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Connection.Partial;
using Infrastructure.Database.HostedService;
using Infrastructure.Database.Migrations.Contracts;
using Infrastructure.Database.Migrations.Repository;
using Infrastructure.Database.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Security.Auth.Admin.Options;
using Xunit;

namespace Api.Tests;

/// <summary>
/// Несколько экземпляров API стартуют одновременно на пустой базе: база создаётся один раз, каждая миграция
/// применяется ровно один раз, суперадминистратор создаётся один, ни один экземпляр не падает. Проверка на отдельной временной базе PostgreSQL
/// (<c>public.migrations</c> общая для базы, поэтому схема теста не подходит)
/// </summary>
public sealed class MigrationLockPostgresTests : IAsyncLifetime
{
    private const int Instances = 3;
    private readonly string _database = "cb_miglock_" + Guid.NewGuid().ToString("N");
    private string _adminConnection = string.Empty;
    private string _connectionString = string.Empty;

    public Task InitializeAsync()
    {
        _adminConnection = Environment.GetEnvironmentVariable(PostgresFactAttribute.ConnectionVariable) ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(_adminConnection))
        {
            _connectionString = new NpgsqlConnectionStringBuilder(_adminConnection) { Database = _database }.ConnectionString;
        }

        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (string.IsNullOrWhiteSpace(_adminConnection))
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(_adminConnection);
        await admin.ExecuteAsync($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)");
    }

    [PostgresFact]
    public async Task Parallel_starts_apply_every_migration_exactly_once()
    {
        var options = Options.Create(new PostgresOptions { ConnectionString = _connectionString, AutoMigration = true });
        IAsyncDbConnection db = new PostgresConnection(options);

        var services = new ServiceCollection();
        services.AddInfrastructure();
        services.AddSingleton(db);
        // Медленные неидемпотентные миграции: без блокировки второй экземпляр успевает прочитать пустой список
        // применённых и выполнить их повторно
        services.AddTransient<IDatabaseMigration>(_ => new ProbeMigration(db, "ProbeLockFirst_299901010001"));
        services.AddTransient<IDatabaseMigration>(_ => new ProbeMigration(db, "ProbeLockSecond_299901010002"));
        await using var provider = services.BuildServiceProvider();
        var registered = provider.GetServices<IDatabaseMigration>().Select(x => x.Id).ToList();

        var starts = Enumerable.Range(0, Instances)
            .Select(_ => new PostgresAutoMigrationHostedService(
                provider,
                options,
                NullLogger<PostgresAutoMigrationHostedService>.Instance,
                db,
                new PostgresDatabaseCreator(options)))
            .Select(service => Task.Run(() => service.StartAsync(CancellationToken.None)))
            .ToList();
        // Ручное применение (/internal/migrations/apply) в то же время идёт под той же блокировкой
        var repository = new MigrationRepository(db, provider);
        starts.Add(Task.Run(async () =>
        {
            await WaitForDatabaseAsync();
            await repository.MigrateUpAsync(CancellationToken.None);
        }));
        await Task.WhenAll(starts);

        await using var connection = new NpgsqlConnection(_connectionString);
        var probeRuns = (await connection.QueryAsync<(string Id, long Runs)>(
            "SELECT id, count(*) FROM migration_lock_probe GROUP BY id ORDER BY id")).ToList();
        Assert.Equal(
            [("ProbeLockFirst_299901010001", 1L), ("ProbeLockSecond_299901010002", 1L)],
            probeRuns);

        var applied = (await connection.QueryAsync<string>("SELECT id FROM public.migrations")).ToList();
        Assert.Equal(registered.Count, applied.Count);
        Assert.Equal(registered.OrderBy(x => x, StringComparer.Ordinal), applied.OrderBy(x => x, StringComparer.Ordinal));

        // Блокировка снята: соединение пула не держит её после старта
        var heldLocks = await connection.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND database = (SELECT oid FROM pg_database WHERE datname = current_database())");
        Assert.Equal(0, heldLocks);

        // Откат снимает ровно последнюю миграцию и её запись
        await repository.MigrateDownAsync(CancellationToken.None);
        Assert.Equal(["ProbeLockFirst_299901010001"],
            await connection.QueryAsync<string>("SELECT id FROM migration_lock_probe"));
        Assert.False(await connection.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM public.migrations WHERE id = 'ProbeLockSecond_299901010002')"));
    }

    [PostgresFact]
    public async Task Parallel_starts_create_one_superadmin()
    {
        var options = Options.Create(new PostgresOptions { ConnectionString = _connectionString, AutoMigration = true });
        IAsyncDbConnection db = new PostgresConnection(options);
        var services = new ServiceCollection();
        services.AddInfrastructure();
        services.AddSingleton(db);
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IPasswordHashService, PlainHashService>();
        await using var provider = services.BuildServiceProvider();
        await new PostgresAutoMigrationHostedService(provider, options, NullLogger<PostgresAutoMigrationHostedService>.Instance,
            db, new PostgresDatabaseCreator(options)).StartAsync(CancellationToken.None);

        var admin = Options.Create(new SuperAdminOptions
        {
            Email = "seed-race@example.test",
            Password = "seed-race-password",
            FullName = "Суперадминистратор",
        });
        var seeds = Enumerable.Range(0, Instances)
            .Select(_ => new SuperAdminSeedHostedService(provider, admin, NullLogger<SuperAdminSeedHostedService>.Instance))
            .Select(seed => Task.Run(() => seed.StartAsync(CancellationToken.None)));
        await Task.WhenAll(seeds);

        await using var connection = new NpgsqlConnection(_connectionString);
        Assert.Equal(1, await connection.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM users WHERE lower(email) = 'seed-race@example.test' AND role = 3"));
    }

    private sealed class PlainHashService : IPasswordHashService
    {
        public string Hash(string password) => "hash:" + password;

        public bool Verify(string password, string passwordHash) => passwordHash == Hash(password);
    }

    /// <summary>
    /// Ручной вызов возможен только после того, как экземпляр API создал базу
    /// </summary>
    private async Task WaitForDatabaseAsync()
    {
        await using var admin = new NpgsqlConnection(_adminConnection);
        for (var attempt = 0; attempt < 200; attempt++)
        {
            if (await admin.ExecuteScalarAsync<bool>(
                    "SELECT EXISTS (SELECT 1 FROM pg_database WHERE datname = @Name)", new { Name = _database }))
            {
                return;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException("База для проверки блокировки миграций не создана");
    }

    private sealed class ProbeMigration(IAsyncDbConnection connection, string id) : IDatabaseMigration
    {
        public string Id => id;

        public Task MigrateUp(CancellationToken token) => connection.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS migration_lock_probe (id TEXT NOT NULL);
            SELECT pg_sleep(0.3);
            INSERT INTO migration_lock_probe (id) VALUES (@Id);
            """, new { Id = id }, token);

        public Task MigrateDown(CancellationToken token) =>
            connection.ExecuteAsync("DELETE FROM migration_lock_probe WHERE id = @Id", new { Id = id }, token);
    }
}
