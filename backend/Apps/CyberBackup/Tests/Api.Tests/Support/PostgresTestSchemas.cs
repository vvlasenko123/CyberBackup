using Dapper;
using Npgsql;

namespace Api.Tests.Support;

/// <summary>
/// Временные схемы PostgreSQL для параллельных тестов. Миграция форума (CB-17) ставит pg_trgm
/// в текущую схему поиска; если расширение попадёт во временную схему одного теста, его
/// <c>DROP SCHEMA … CASCADE</c> удалит расширение посреди миграций соседнего теста
/// («referenced operator class was concurrently dropped»). Поэтому расширение заранее ставится в <c>public</c>.
/// </summary>
internal static class PostgresTestSchemas
{
    public static async Task CreateAsync(NpgsqlConnection admin, string schema)
    {
        try
        {
            await admin.ExecuteAsync("CREATE EXTENSION IF NOT EXISTS pg_trgm SCHEMA public");
        }
        catch (PostgresException error) when (error.SqlState is PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.DuplicateObject)
        {
            // параллельный тест поставил расширение одновременно с нами
        }

        await admin.ExecuteAsync($"CREATE SCHEMA {schema}");
    }
}
