using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Application.Observability;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Api.Observability;

/// <summary>
/// CB-11: публикует результат проверок готовности (postgres, minio из <c>AddReadinessChecks</c>) в метрики:
/// <c>cyber.health.status</c> (1 — здорова, 0.5 — частично, 0 — недоступна) и длительность проверки.
/// Проверки запускает встроенный HealthCheckPublisherHostedService с периодом из <see cref="ObservabilityOptions"/>
/// </summary>
public sealed class HealthMetricsPublisher : IHealthCheckPublisher
{
    private readonly ConcurrentDictionary<string, (double Status, double DurationSeconds)> _latest = new();

    /// <summary>Создать публикатор и его наблюдаемые показатели</summary>
    public HealthMetricsPublisher()
    {
        CyberMetrics.Meter.CreateObservableGauge("cyber.health.status", ObserveStatus, unit: "1",
            description: "Состояние зависимости по проверке готовности: 1 здорова, 0.5 частично, 0 недоступна");
        CyberMetrics.Meter.CreateObservableGauge("cyber.health.check.duration", ObserveDuration, unit: "s",
            description: "Длительность последней проверки готовности зависимости");
    }

    /// <inheritdoc />
    public Task PublishAsync(HealthReport report, CancellationToken cancellationToken)
    {
        foreach (var (name, entry) in report.Entries)
        {
            var status = entry.Status switch
            {
                HealthStatus.Healthy => 1.0,
                HealthStatus.Degraded => 0.5,
                _ => 0.0
            };
            _latest[name] = (status, entry.Duration.TotalSeconds);
        }

        return Task.CompletedTask;
    }

    /// <summary>Последнее состояние проверки (для тестов)</summary>
    public double? StatusOf(string check) => _latest.TryGetValue(check, out var value) ? value.Status : null;

    private IEnumerable<Measurement<double>> ObserveStatus() =>
        _latest.Select(pair => new Measurement<double>(pair.Value.Status, new KeyValuePair<string, object?>("check", pair.Key)));

    private IEnumerable<Measurement<double>> ObserveDuration() =>
        _latest.Select(pair => new Measurement<double>(pair.Value.DurationSeconds, new KeyValuePair<string, object?>("check", pair.Key)));
}
