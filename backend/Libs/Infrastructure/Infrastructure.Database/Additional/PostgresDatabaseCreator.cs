using Infrastructure.Database.Base.Constants;
using Infrastructure.Database.Options;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Infrastructure.Database.Additional;

/// <summary>
/// Создатель базы в постгрес
/// </summary>
public sealed class PostgresDatabaseCreator
{
    private readonly PostgresOptions _options;

    public PostgresDatabaseCreator(IOptions<PostgresOptions> options)
    {
        _options = options.Value;
    }

    /// <summary>
    /// Создает бд, если она не была создана
    /// </summary>
    public async Task CreatedAsync(CancellationToken cancellationToken)
    {
        var builder = new NpgsqlConnectionStringBuilder(_options.ConnectionString);

        var databaseName = builder.Database;

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("Имя базы данных не должно быть пустым");
        }

        builder.Database = DbConst.Database.Postgres;
        // CB-13: одно соединение со служебной базой при старте — без собственного пула, который иначе держал бы
        // соединение до Connection Idle Lifetime и занимал место в max_connections рядом с рабочим пулом
        builder.Pooling = false;

        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM pg_database WHERE datname = @name";
        command.Parameters.AddWithValue("name", databaseName);

        var exists = await command.ExecuteScalarAsync(cancellationToken);

        if (exists is not null)
        {
            return;
        }

        command.Parameters.Clear();
        command.CommandText = $"CREATE DATABASE {QuoteIdentifier(databaseName)}";

        try
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (PostgresException error) when (error.SqlState is PostgresErrorCodes.DuplicateDatabase or PostgresErrorCodes.UniqueViolation)
        {
            // Несколько экземпляров API стартуют одновременно: базу успел создать соседний — это не ошибка
        }
    }

    /// <summary>
    /// Имя базы в кавычках идентификатора (CREATE DATABASE не принимает параметры)
    /// </summary>
    private static string QuoteIdentifier(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";
}