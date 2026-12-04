using System.Runtime.CompilerServices;
using Infrastructure.Logging.Host.Configuration;
using Microsoft.Extensions.Hosting;
using Serilog;
using Infrastructure.Logging.Redaction;
[assembly: InternalsVisibleTo("Infrastructure.Hosting")]

namespace Infrastructure.Logging.Host;

/// <summary>
/// Добавелние настроек Serilog
/// </summary>
internal static class SerilogStartUp
{
    /// <summary>
    /// Поключение Serilog
    /// </summary>
    public static IHostBuilder UseCyberSerilog(this IHostBuilder builder)
    {
        // bootstrap для раннего лога ошибок, потом используем финальный логгер
        Log.Logger = new LoggerConfiguration()
            .Enrich.With<TokenRedactingEnricher>()
            .WriteTo.Console(new TokenRedactingTextFormatter())
            .CreateBootstrapLogger();

        builder.UseSerilog(configureLogger: (context, provider, config) =>
        {
            // финальный логгер; trace id и span id Serilog берёт из Activity.Current (CB-11: выводятся в stdout,
            // приёмник OTLP регистрируется в DI и подключается через ReadFrom.Services)
            config.Configure(context, provider);
        });
        
        return builder;
    }
}
