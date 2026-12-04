using System.Diagnostics.Metrics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Application.Observability;

namespace Api.Observability.ClientTelemetry;

/// <summary>Пачка событий от браузера (тело <c>POST /public/api/v1/client-telemetry</c>)</summary>
public sealed class ClientTelemetryBatch
{
    /// <summary>Версия сборки фронтенда (VITE_APP_VERSION)</summary>
    public string? Release { get; init; }

    /// <summary>События</summary>
    public List<ClientTelemetryEvent>? Events { get; init; }
}

/// <summary>Ошибка JavaScript или замер Web Vitals</summary>
public sealed class ClientTelemetryEvent
{
    /// <summary><c>error</c> или <c>vital</c></summary>
    public string? Type { get; init; }

    /// <summary>Маршрут без query (например, <c>/labs/:id</c>)</summary>
    public string? Route { get; init; }

    /// <summary>Ошибка: источник (<c>error</c>, <c>unhandledrejection</c>)</summary>
    public string? Source { get; init; }

    /// <summary>Ошибка: сообщение</summary>
    public string? Message { get; init; }

    /// <summary>Ошибка: стек (усечённый на клиенте)</summary>
    public string? Stack { get; init; }

    /// <summary>Замер: LCP, INP или CLS</summary>
    public string? Name { get; init; }

    /// <summary>Замер: значение (мс для LCP и INP, без единиц для CLS)</summary>
    public double? Value { get; init; }
}

/// <summary>
/// CB-11: проверяет и записывает телеметрию фронтенда. Ошибки — в журнал категории <c>Api.ClientTelemetry</c>
/// (без пользователя, IP и query string; текст очищен <see cref="TelemetryRedaction"/>) и в счётчик,
/// Web Vitals — в гистограммы с оценкой по порогам web.dev. Метки метрик — только из закрытых списков
/// </summary>
public sealed partial class ClientTelemetryRecorder
{
    /// <summary>Максимальный размер тела, байт</summary>
    public const int MaxBodyBytes = 16 * 1024;

    /// <summary>Событий в одной пачке</summary>
    public const int MaxEvents = 20;

    /// <summary>Длина сообщения об ошибке</summary>
    public const int MaxMessageLength = 300;

    /// <summary>Длина стека</summary>
    public const int MaxStackLength = 2000;

    private const string UnknownRoute = "unknown";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        MaxDepth = 4,
        NumberHandling = JsonNumberHandling.Strict
    };

    private static readonly Counter<long> ClientErrors = CyberMetrics.Meter.CreateCounter<long>(
        "cyber.client.errors", unit: "{error}", description: "Ошибки JavaScript в браузере по источнику");

    private static readonly Counter<long> RejectedBatches = CyberMetrics.Meter.CreateCounter<long>(
        "cyber.client.telemetry.rejected", unit: "{batch}", description: "Отклонённые пачки телеметрии фронтенда");

    private static readonly Dictionary<string, Vital> Vitals = new(StringComparer.OrdinalIgnoreCase)
    {
        ["LCP"] = new Vital("LCP", 2500, 4000, 120_000, CyberMetrics.Meter.CreateHistogram<double>(
            "cyber.client.web_vitals.lcp", unit: "ms", description: "Largest Contentful Paint",
            advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [500, 1000, 1500, 2000, 2500, 3000, 4000, 6000, 10000, 20000] })),
        ["INP"] = new Vital("INP", 200, 500, 60_000, CyberMetrics.Meter.CreateHistogram<double>(
            "cyber.client.web_vitals.inp", unit: "ms", description: "Interaction to Next Paint",
            advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [50, 100, 150, 200, 300, 500, 800, 1500, 3000] })),
        ["CLS"] = new Vital("CLS", 0.1, 0.25, 10, CyberMetrics.Meter.CreateHistogram<double>(
            "cyber.client.web_vitals.cls", unit: "1", description: "Cumulative Layout Shift",
            advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.01, 0.025, 0.05, 0.1, 0.15, 0.25, 0.5, 1] }))
    };

    private readonly ILogger _logger;

    /// <summary>Создать приёмник</summary>
    public ClientTelemetryRecorder(ILoggerFactory loggers)
    {
        _logger = loggers.CreateLogger("Api.ClientTelemetry");
    }

    /// <summary>Разобрать тело. null — тело не JSON нужной формы или превышены лимиты</summary>
    public static ClientTelemetryBatch? Parse(ReadOnlySpan<byte> body)
    {
        try
        {
            var batch = JsonSerializer.Deserialize<ClientTelemetryBatch>(body, Json);
            return batch?.Events is { Count: > 0 and <= MaxEvents } ? batch : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Учесть отклонённую пачку</summary>
    public static void Rejected(string reason) =>
        RejectedBatches.Add(1, new KeyValuePair<string, object?>("reason", reason));

    /// <summary>Записать пачку; возвращает число принятых событий</summary>
    public int Record(ClientTelemetryBatch batch)
    {
        var release = NormalizeRelease(batch.Release);
        var accepted = 0;

        foreach (var item in batch.Events ?? [])
        {
            var route = NormalizeRoute(item.Route);
            switch (item.Type?.ToLowerInvariant())
            {
                case "error":
                    RecordError(item, route, release);
                    accepted++;
                    break;
                case "vital" when RecordVital(item, route, release):
                    accepted++;
                    break;
            }
        }

        return accepted;
    }

    private void RecordError(ClientTelemetryEvent item, string route, string release)
    {
        var source = item.Source?.ToLowerInvariant() switch
        {
            "error" => "error",
            "unhandledrejection" => "unhandledrejection",
            _ => "other"
        };
        ClientErrors.Add(1, new KeyValuePair<string, object?>("source", source));

        // Не Error: сбой в браузере не значит сбой сервера, а запись и так видна по категории Api.ClientTelemetry
        _logger.LogWarning(
            "Ошибка фронтенда ({ClientErrorSource}) на {ClientRoute}, сборка {ClientRelease}: {ClientErrorMessage}. Стек: {ClientErrorStack}",
            source, route, release,
            TelemetryRedaction.Clean(item.Message, MaxMessageLength),
            TelemetryRedaction.Clean(item.Stack, MaxStackLength));
    }

    private bool RecordVital(ClientTelemetryEvent item, string route, string release)
    {
        if (item.Name is null || !Vitals.TryGetValue(item.Name, out var vital)
            || item.Value is not { } value || !double.IsFinite(value) || value < 0 || value > vital.Max)
        {
            return false;
        }

        // Оценка считается на сервере: значение от клиента не определяет метку
        var rating = value <= vital.Good ? "good" : value <= vital.Poor ? "needs-improvement" : "poor";
        vital.Histogram.Record(value, new KeyValuePair<string, object?>("rating", rating));
        _logger.LogDebug("Web Vitals {VitalName}={VitalValue} ({VitalRating}) на {ClientRoute}, сборка {ClientRelease}",
            vital.Name, value, rating, route, release);
        return true;
    }

    /// <summary>
    /// Маршрут без query и хэша; идентификаторы (GUID, числа, длинные токены) заменяются на <c>:id</c>
    /// </summary>
    public static string NormalizeRoute(string? route)
    {
        if (string.IsNullOrWhiteSpace(route) || route[0] != '/' || route.Length > 300)
        {
            return UnknownRoute;
        }

        var path = route.Split('?', '#')[0];
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Take(8)
            .Select(segment => IdLike().IsMatch(segment) ? ":id"
                : SafeSegment().IsMatch(segment) ? segment.ToLowerInvariant()
                : ":id");
        var normalized = "/" + string.Join('/', segments);
        return normalized.Length <= 100 ? normalized : normalized[..100];
    }

    /// <summary>Версия сборки: только безопасные символы, иначе <c>unknown</c></summary>
    public static string NormalizeRelease(string? release) =>
        release is { Length: > 0 and <= 40 } && ReleasePattern().IsMatch(release) ? release : "unknown";

    [GeneratedRegex(@"^(?:\d+|[0-9a-fA-F]{8}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{12}|[A-Za-z0-9_\-]{25,})$", RegexOptions.CultureInvariant)]
    private static partial Regex IdLike();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_\-]{0,30}$|^:[a-zA-Z]{1,20}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeSegment();

    [GeneratedRegex(@"^[0-9A-Za-z.+_\-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex ReleasePattern();

    private sealed record Vital(string Name, double Good, double Poor, double Max, Histogram<double> Histogram);
}
