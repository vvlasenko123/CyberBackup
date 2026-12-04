using Dapper;
using Npgsql;

namespace Infrastructure.Database.Connection.Partial;

/// <summary>
/// Асинхронные методы для постгреса
/// </summary>
public sealed partial class PostgresConnection
{
    /// <summary>
    /// Создание и открытие соединения
    /// </summary>
    public async Task<NpgsqlConnection> CreateConnectionAsync(CancellationToken token)
    {
        var connection = new NpgsqlConnection(_connectionString);

        await connection.OpenAsync(token);

        return connection;
    }

    /// <summary>
    /// Выполнение команды. Токен отмены доходит до Npgsql (CB-13): при обрыве запроса клиентом команда
    /// отменяется на сервере, а соединение возвращается в пул, а не держится до конца запроса
    /// </summary>
    public async Task<int> ExecuteAsync(string sql, object? param, CancellationToken token)
    {
        await using var connection = await CreateConnectionAsync(token);
        return await connection.ExecuteAsync(new CommandDefinition(sql, param, cancellationToken: token));
    }

    /// <summary>
    /// Получение списка
    /// </summary>
    public async Task<IReadOnlyCollection<T>> QueryAsync<T>(string sql, object? param, CancellationToken token)
    {
        await using var connection = await CreateConnectionAsync(token);
        var result = await connection.QueryAsync<T>(new CommandDefinition(sql, param, cancellationToken: token));

        return result.ToList();
    }

    /// <summary>
    /// Получение одного значения
    /// </summary>
    public async Task<T?> QueryFirstOrDefaultAsync<T>(string sql, object? param, CancellationToken token)
    {
        await using var connection = await CreateConnectionAsync(token);
        return await connection.QueryFirstOrDefaultAsync<T>(new CommandDefinition(sql, param, cancellationToken: token));
    }
}