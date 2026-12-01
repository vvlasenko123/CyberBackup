using Xunit;

namespace Api.Tests.Support;

public sealed class PostgresFactAttribute : FactAttribute
{
    internal const string ConnectionVariable = "CYBERBACKUP_TEST_POSTGRES";

    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionVariable)))
        {
            Skip = $"Set {ConnectionVariable} to a disposable PostgreSQL database to run this test.";
        }
    }
}
