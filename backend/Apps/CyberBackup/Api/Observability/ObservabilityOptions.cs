using Microsoft.Extensions.Options;

namespace Api.Observability;

/// <summary>
/// CB-11: экспорт трассировок, метрик и журналов в OTLP. По умолчанию выключено: окружение без коллектора
/// не тратит ресурсы на сбор и не пишет ошибки соединения. Секция <c>ObservabilityOptions</c>,
/// например <c>ObservabilityOptions__Enabled=true</c>, <c>ObservabilityOptions__OtlpEndpoint=http://otel-collector:4317</c>
/// </summary>
public sealed class ObservabilityOptions : IValidateOptions<ObservabilityOptions>
{
    /// <summary>Включить OpenTelemetry</summary>
    public bool Enabled { get; init; }

    /// <summary>Адрес OTLP/gRPC коллектора</summary>
    public string OtlpEndpoint { get; init; } = "http://localhost:4317";

    /// <summary>service.name в трассах, метриках и журналах</summary>
    public string ServiceName { get; init; } = "cyberbackup-api";

    /// <summary>deployment.environment; пусто — имя окружения ASP.NET Core</summary>
    public string? Environment { get; init; }

    /// <summary>Доля трасс, которые записываются (0..1). Решение родителя (traceparent) сохраняется</summary>
    public double TraceSampleRatio { get; init; } = 1.0;

    /// <summary>Отправлять журналы Serilog в OTLP (в Loki через коллектор). Консольный вывод остаётся</summary>
    public bool ExportLogs { get; init; } = true;

    /// <summary>Период выгрузки метрик, секунды</summary>
    public int MetricExportIntervalSeconds { get; init; } = 15;

    /// <summary>Как часто публиковать результат проверок готовности (PostgreSQL, MinIO) в метрику, секунды</summary>
    public int HealthPublishIntervalSeconds { get; init; } = 15;

    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, ObservabilityOptions options)
    {
        if (!options.Enabled)
        {
            return ValidateOptionsResult.Success;
        }

        var errors = new List<string>();
        if (!Uri.TryCreate(options.OtlpEndpoint, UriKind.Absolute, out var endpoint)
            || endpoint.Scheme is not ("http" or "https"))
        {
            errors.Add("ObservabilityOptions.OtlpEndpoint должен быть абсолютным http(s)-адресом");
        }

        if (string.IsNullOrWhiteSpace(options.ServiceName))
        {
            errors.Add("ObservabilityOptions.ServiceName обязателен");
        }

        if (options.TraceSampleRatio is < 0 or > 1)
        {
            errors.Add("ObservabilityOptions.TraceSampleRatio должен быть от 0 до 1");
        }

        if (options.MetricExportIntervalSeconds is < 1 or > 300 || options.HealthPublishIntervalSeconds is < 5 or > 300)
        {
            errors.Add("ObservabilityOptions: интервалы выгрузки 1–300 с, проверок 5–300 с");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
