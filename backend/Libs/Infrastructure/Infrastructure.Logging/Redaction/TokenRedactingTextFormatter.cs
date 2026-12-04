using System.Globalization;
using Serilog.Events;
using Serilog.Formatting;
using Serilog.Formatting.Display;

namespace Infrastructure.Logging.Redaction;

/// <summary>Also sanitizes rendered messages and exception text written to container stdout.</summary>
public sealed class TokenRedactingTextFormatter : ITextFormatter
{
    private readonly MessageTemplateTextFormatter _inner = new(
        "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}", CultureInfo.InvariantCulture);

    // CB-11: события внутри запроса или трассы несут trace id — по нему запись находится в Grafana и в ответе об ошибке
    private readonly MessageTemplateTextFormatter _withTrace = new(
        "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj} (traceId {TraceId}){NewLine}{Exception}", CultureInfo.InvariantCulture);

    /// <inheritdoc />
    public void Format(LogEvent logEvent, TextWriter output)
    {
        using var buffer = new StringWriter(CultureInfo.InvariantCulture);
        (logEvent.TraceId is null ? _inner : _withTrace).Format(logEvent, buffer);
        output.Write(TokenRedactor.Redact(buffer.ToString()));
    }
}
