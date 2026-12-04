using System.Collections.Concurrent;
using Dapper;
using Infrastructure.Database.Connection.Contracts;
using Npgsql;

/// <summary>
/// Соединение для проверок, которое собирает планы всех выполненных запросов: в каждой сессии включается
/// auto_explain с уровнем NOTICE, и план приходит клиенту уведомлением. Так проверяются настоящие запросы
/// репозиториев с настоящими параметрами, без копий SQL в проверках
/// </summary>
sealed class PlanCapturingConnection(string connectionString) : IAsyncDbConnection
{
    private readonly ConcurrentQueue<string> _plans = new();

    public bool Capture { get; set; }

    /// <summary>
    /// Выполнить действие и вернуть планы запросов, которые оно выполнило
    /// </summary>
    public async Task<IReadOnlyList<string>> PlansOf(Func<Task> action)
    {
        _plans.Clear();
        Capture = true;
        try
        {
            await action();
        }
        finally
        {
            Capture = false;
        }

        return _plans.ToList();
    }

    public async Task<NpgsqlConnection> CreateConnectionAsync(CancellationToken token)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(token);
        if (Capture)
        {
            connection.Notice += (_, args) =>
            {
                if (args.Notice.MessageText.Contains("Query Text:", StringComparison.Ordinal))
                    _plans.Enqueue(args.Notice.MessageText);
            };
            await connection.ExecuteAsync("""
                LOAD 'auto_explain';
                SET auto_explain.log_min_duration = 0;
                SET auto_explain.log_level = notice;
                SET auto_explain.log_analyze = true;
                SET auto_explain.log_timing = false;
                """);
        }

        return connection;
    }

    public async Task<int> ExecuteAsync(string sql, object? param, CancellationToken cancellationToken)
    {
        await using var connection = await CreateConnectionAsync(cancellationToken);
        return await connection.ExecuteAsync(new CommandDefinition(sql, param, cancellationToken: cancellationToken));
    }

    public async Task<IReadOnlyCollection<T>> QueryAsync<T>(string sql, object? param, CancellationToken cancellationToken)
    {
        await using var connection = await CreateConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<T>(new CommandDefinition(sql, param, cancellationToken: cancellationToken))).ToList();
    }

    public async Task<T?> QueryFirstOrDefaultAsync<T>(string sql, object? param, CancellationToken cancellationToken)
    {
        await using var connection = await CreateConnectionAsync(cancellationToken);
        return await connection.QueryFirstOrDefaultAsync<T>(new CommandDefinition(sql, param, cancellationToken: cancellationToken));
    }
}
