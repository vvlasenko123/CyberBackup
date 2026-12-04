using Infrastructure.Logging.Redaction;
using Serilog;
using Serilog.Core;
using Serilog.Events;

var cases = new (string Name, Action<ILogger> Write, string[] Secrets)[]
{
    ("request start/finish query properties", log => log.Information("GET {RequestPath}{QueryString}",
        "/notification-hub", "?safe=visible&access_token=sentinel-access-123&refresh_token=sentinel-refresh-456"),
        ["sentinel-access-123", "sentinel-refresh-456"]),
    ("case-insensitive and URL-encoded parameter names", log => log.Information("GET {Url}",
        "/notification-hub?%61ccess%5Ftoken=sentinel-encoded-789&REFRESH_TOKEN=sentinel-uppercase-987"),
        ["sentinel-encoded-789", "sentinel-uppercase-987"]),
    ("password reset link token in query", log => log.Information("GET {RequestPath}{QueryString}",
        "/public/auth/password/reset/validate", "?token=sentinel-reset-123&safe=visible"),
        ["sentinel-reset-123"]),
    ("named token and authorization properties", log => log.ForContext("AccessToken", "sentinel-property-123")
        .ForContext("Authorization", "Bearer sentinel-header-456").Information("Request accepted"),
        ["sentinel-property-123", "sentinel-header-456"]),
    ("nested structured values", log => log.ForContext("Request", new Dictionary<string, object>
        {
            ["RefreshToken"] = "sentinel-nested-123",
            ["Items"] = new[] { "/notification-hub?access_token=sentinel-array-456" }
        }, destructureObjects: true).Information("Nested request"),
        ["sentinel-nested-123", "sentinel-array-456"]),
    ("literal messages and exception text in stdout", log => log.Error(
        new InvalidOperationException("Failed /notification-hub?access_token=sentinel-exception-123"),
        "Authorization: Bearer sentinel-literal-456"),
        ["sentinel-exception-123", "sentinel-literal-456"])
};

foreach (var test in cases)
{
    var sink = new CaptureSink();
    using var logger = new LoggerConfiguration().Enrich.With<TokenRedactingEnricher>().WriteTo.Sink(sink).CreateLogger();
    test.Write(logger);
    if (sink.Output is null || !(sink.Output.Contains("[REDACTED]") || sink.Properties.Contains("[REDACTED]")))
        throw new Exception(test.Name + ": no redaction marker");
    foreach (var secret in test.Secrets)
        if (sink.Output.Contains(secret)) throw new Exception(test.Name + ": token leaked to stdout");
    if (test.Name != "literal messages and exception text in stdout")
        foreach (var secret in test.Secrets)
            if (sink.Properties.Contains(secret)) throw new Exception(test.Name + ": token leaked in structured properties");
    if (test.Name == "request start/finish query properties" && !sink.Output.Contains("safe=visible"))
        throw new Exception("Non-sensitive query parameter was lost");
    Console.WriteLine("PASS " + test.Name);
}

var control = new CaptureSink();
using (var logger = new LoggerConfiguration().Enrich.With<TokenRedactingEnricher>().WriteTo.Sink(control).CreateLogger())
    logger.Information("GET {RequestPath}{QueryString}", "/public/users", "?page=2&search=student");
if (control.Output is null || !control.Output.Contains("?page=2&search=student"))
    throw new Exception("Ordinary request logging changed unexpectedly");
Console.WriteLine("PASS ordinary request logging is preserved");

// CB-11: внешний приёмник (OTLP → Loki) получает исключение без токенов, trace id и span id сохраняются
var exported = new RawSink();
using (var logger = new LoggerConfiguration().Enrich.With<TokenRedactingEnricher>()
           .WriteTo.Sink(new TokenRedactingSink(exported)).CreateLogger())
using (var activity = new System.Diagnostics.Activity("check").Start())
{
    logger.Error(new InvalidOperationException("Failed /notification-hub?access_token=sentinel-otlp-123"),
        "Request {Path}", "/notification-hub?access_token=sentinel-otlp-456");
    var logEvent = exported.Event ?? throw new Exception("OTLP sink: no event");
    var exceptionText = logEvent.Exception?.ToString() + logEvent.Exception?.Message;
    if (exceptionText.Contains("sentinel-otlp-123")) throw new Exception("OTLP sink: token leaked in exception");
    if (!exceptionText.Contains("InvalidOperationException")) throw new Exception("OTLP sink: exception type lost");
    if (logEvent.Properties["Path"].ToString().Contains("sentinel-otlp-456")) throw new Exception("OTLP sink: token leaked in property");
    if (logEvent.TraceId != activity.TraceId) throw new Exception("OTLP sink: trace id lost");
    var console = new StringWriter();
    new TokenRedactingTextFormatter().Format(logEvent, console);
    if (!console.ToString().Contains("traceId " + activity.TraceId.ToHexString()))
        throw new Exception("Console output has no traceId");
}
Console.WriteLine("PASS OTLP sink redacts exceptions and keeps trace context; console shows traceId");

sealed class RawSink : ILogEventSink
{
    public LogEvent? Event { get; private set; }

    public void Emit(LogEvent logEvent) => Event = logEvent;
}

sealed class CaptureSink : ILogEventSink
{
    public string? Output { get; private set; }
    public string Properties { get; private set; } = "";

    public void Emit(LogEvent logEvent)
    {
        using var writer = new StringWriter();
        new TokenRedactingTextFormatter().Format(logEvent, writer);
        Output = writer.ToString();
        Properties = string.Join(";", logEvent.Properties.Select(property => property.Value.ToString()));
    }
}
