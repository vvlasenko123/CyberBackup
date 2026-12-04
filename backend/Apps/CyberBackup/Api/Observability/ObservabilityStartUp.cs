using System.Reflection;
using Api.Observability.ClientTelemetry;
using Application.Observability;
using Infrastructure.Logging.Redaction;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Core;
using Serilog.Sinks.OpenTelemetry;

namespace Api.Observability;

/// <summary>
/// CB-11: наблюдаемость API. Приём телеметрии фронтенда работает всегда (пишет в журнал и метрики),
/// OpenTelemetry — только при <c>ObservabilityOptions__Enabled=true</c>
/// </summary>
public static class ObservabilityStartUp
{
    /// <summary>Meter встроенных метрик платформы, которые экспортируются вместе с метриками приложения</summary>
    internal static readonly string[] PlatformMeters =
    [
        "Microsoft.AspNetCore.Hosting",
        "Microsoft.AspNetCore.Server.Kestrel",
        "Microsoft.AspNetCore.Http.Connections",
        "Microsoft.AspNetCore.Routing",
        "Microsoft.AspNetCore.Diagnostics",
        "Microsoft.AspNetCore.RateLimiting",
        "System.Net.Http",
        "System.Runtime",
        "Npgsql"
    ];

    /// <summary>
    /// Зарегистрировать телеметрию фронтенда и, если включено, OpenTelemetry (трассы, метрики, журналы в OTLP)
    /// </summary>
    public static IServiceCollection AddCyberObservability(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.AddOptions<ObservabilityOptions>()
            .BindConfiguration(nameof(ObservabilityOptions))
            .ValidateOnStart();
        services.AddSingleton<Microsoft.Extensions.Options.IValidateOptions<ObservabilityOptions>, ObservabilityOptions>();
        services.AddSingleton<ClientTelemetryRecorder>();

        var options = configuration.GetSection(nameof(ObservabilityOptions)).Get<ObservabilityOptions>()
                      ?? new ObservabilityOptions();
        if (!options.Enabled)
        {
            return services;
        }

        var version = Assembly.GetEntryAssembly()?
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        var deployment = string.IsNullOrWhiteSpace(options.Environment) ? environment.EnvironmentName : options.Environment;
        var otlpEndpoint = new Uri(options.OtlpEndpoint);

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(options.ServiceName, serviceVersion: version, serviceInstanceId: System.Environment.MachineName)
                .AddAttributes([new KeyValuePair<string, object>("deployment.environment.name", deployment)]))
            .WithTracing(tracing => tracing
                .SetSampler(new BackgroundNoiseSampler(options.TraceSampleRatio))
                .AddAspNetCoreInstrumentation(aspNet =>
                {
                    // Пробы готовности (docker, коллектор) раз в несколько секунд — шум; их видно в метриках
                    aspNet.Filter = context => !context.Request.Path.StartsWithSegments("/health");
                    aspNet.RecordException = false;
                })
                .AddHttpClientInstrumentation(http => http.RecordException = false)
                .AddNpgsql()
                .AddProcessor(new TelemetryPrivacyProcessor())
                .AddOtlpExporter(otlp => otlp.Endpoint = otlpEndpoint))
            .WithMetrics(metrics => metrics
                .AddMeter(PlatformMeters)
                .AddMeter(CyberMetrics.MeterName)
                .AddOtlpExporter((otlp, reader) =>
                {
                    otlp.Endpoint = otlpEndpoint;
                    reader.PeriodicExportingMetricReaderOptions.ExportIntervalMilliseconds =
                        options.MetricExportIntervalSeconds * 1000;
                }));

        services.AddSingleton<HealthMetricsPublisher>();
        services.AddSingleton<IHealthCheckPublisher>(provider => provider.GetRequiredService<HealthMetricsPublisher>());
        services.Configure<HealthCheckPublisherOptions>(publisher =>
        {
            publisher.Delay = TimeSpan.FromSeconds(5);
            publisher.Period = TimeSpan.FromSeconds(options.HealthPublishIntervalSeconds);
            publisher.Predicate = registration => registration.Tags.Contains("ready");
        });

        if (options.ExportLogs)
        {
            // Serilog подключает ILogEventSink из DI (ReadFrom.Services в Infrastructure.Logging);
            // trace id и span id события уходят в Loki вместе с записью
            services.AddSingleton<ILogEventSink>(_ => new TokenRedactingSink(new LoggerConfiguration()
                .MinimumLevel.Verbose()
                .WriteTo.OpenTelemetry(otlp =>
                {
                    otlp.Endpoint = options.OtlpEndpoint;
                    otlp.Protocol = OtlpProtocol.Grpc;
                    otlp.IncludedData = IncludedData.MessageTemplateTextAttribute
                                        | IncludedData.TraceIdField
                                        | IncludedData.SpanIdField
                                        | IncludedData.SpecRequiredResourceAttributes
                                        | IncludedData.SourceContextAttribute;
                    otlp.ResourceAttributes = new Dictionary<string, object>
                    {
                        ["service.name"] = options.ServiceName,
                        ["service.version"] = version,
                        ["deployment.environment.name"] = deployment
                    };
                })
                .CreateLogger()));
        }

        return services;
    }
}
