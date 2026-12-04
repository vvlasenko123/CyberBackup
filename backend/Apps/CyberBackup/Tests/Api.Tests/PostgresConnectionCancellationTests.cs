using System.Diagnostics;
using Api.Tests.Support;
using Dapper;
using Infrastructure.Database.Connection.Partial;
using Infrastructure.Database.Options;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;

namespace Api.Tests;

/// <summary>
/// CB-13: токен отмены запроса доходит до PostgreSQL — долгая команда отменяется на сервере,
/// а не занимает соединение пула до своего конца.
/// </summary>
public sealed class PostgresConnectionCancellationTests
{
    [PostgresFact]
    public async Task Cancelled_query_stops_on_the_server()
    {
        var connectionString = Environment.GetEnvironmentVariable(PostgresFactAttribute.ConnectionVariable)!;
        var marker = "cb13_cancel_" + Guid.NewGuid().ToString("N");
        var db = new PostgresConnection(Options.Create(new PostgresOptions { ConnectionString = connectionString }));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            db.QueryAsync<int>($"SELECT 1 AS {marker} FROM pg_sleep(30)", null, cancellation.Token));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"cancellation took {watch.Elapsed}");
        await using var admin = new NpgsqlConnection(connectionString);
        var stillRunning = await admin.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM pg_stat_activity WHERE state = 'active' AND query LIKE @Pattern AND pid <> pg_backend_pid()",
            new { Pattern = $"%{marker}%" });
        Assert.Equal(0, stillRunning);
    }
}
