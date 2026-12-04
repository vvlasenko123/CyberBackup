using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Application.Observability;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Tests.Support;

/// <summary>
/// Слушает инструменты Meter приложения (<see cref="CyberMetrics.MeterName"/>) и запоминает замеры.
/// Meter общий для процесса, поэтому классы с этим слушателем входят в коллекцию <c>metrics</c> без параллельного запуска
/// </summary>
internal sealed class MetricCapture : IDisposable
{
    private readonly MeterListener _listener = new();
    private readonly ConcurrentQueue<(string Instrument, double Value, Dictionary<string, object?> Tags)> _measurements = new();

    public MetricCapture()
    {
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == CyberMetrics.MeterName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Add(instrument, value, tags));
        _listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) => Add(instrument, value, tags));
        _listener.Start();
    }

    /// <summary>Сколько замеров инструмента с меткой <paramref name="tag"/> = <paramref name="value"/> (сумма значений)</summary>
    public double Sum(string instrument, string tag, string value) => _measurements
        .Where(x => x.Instrument == instrument && Equals(x.Tags.GetValueOrDefault(tag), value))
        .Sum(x => x.Value);

    /// <summary>Все замеры инструмента</summary>
    public IReadOnlyList<(double Value, Dictionary<string, object?> Tags)> Of(string instrument) => _measurements
        .Where(x => x.Instrument == instrument)
        .Select(x => (x.Value, x.Tags))
        .ToList();

    /// <summary>Опросить наблюдаемые показатели</summary>
    public void Observe() => _listener.RecordObservableInstruments();

    public void Dispose() => _listener.Dispose();

    private void Add(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var copy = new Dictionary<string, object?>();
        foreach (var tag in tags)
        {
            copy[tag.Key] = tag.Value;
        }

        _measurements.Enqueue((instrument.Name, value, copy));
    }
}

/// <summary>Коллекция тестов, которые читают общий Meter: запускаются после остальных, по одной</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MetricsCollection
{
    public const string Name = "metrics";
}

/// <summary>Фабрика журналов, которая запоминает уровень, категорию и итоговый текст записи</summary>
internal sealed class CapturingLoggerFactory : ILoggerFactory, ILoggerProvider
{
    public ConcurrentQueue<(string Category, LogLevel Level, string Message)> Entries { get; } = new();

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(this, categoryName);

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public void Dispose()
    {
    }

    private sealed class CapturingLogger(CapturingLoggerFactory owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            owner.Entries.Enqueue((category, logLevel, formatter(state, exception)));
    }
}
