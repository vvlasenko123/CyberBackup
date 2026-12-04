using Serilog.Core;
using Serilog.Events;

namespace Infrastructure.Logging.Redaction;

/// <summary>
/// CB-11: обёртка для внешних приёмников журнала (OTLP → Loki). Свойства событий уже очищены
/// <see cref="TokenRedactingEnricher"/>, а текст исключения приёмник пишет сам — здесь он заменяется очищенной копией,
/// как это делает <see cref="TokenRedactingTextFormatter"/> для stdout. trace id и span id события сохраняются
/// </summary>
public sealed class TokenRedactingSink : ILogEventSink, IDisposable
{
    private readonly ILogEventSink _inner;

    /// <summary>Обернуть приёмник</summary>
    public TokenRedactingSink(ILogEventSink inner)
    {
        _inner = inner;
    }

    /// <inheritdoc />
    public void Emit(LogEvent logEvent)
    {
        if (logEvent.Exception is null)
        {
            _inner.Emit(logEvent);
            return;
        }

        _inner.Emit(new LogEvent(
            logEvent.Timestamp,
            logEvent.Level,
            new RedactedException(logEvent.Exception),
            logEvent.MessageTemplate,
            logEvent.Properties.Select(property => new LogEventProperty(property.Key, property.Value)),
            logEvent.TraceId ?? default,
            logEvent.SpanId ?? default));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        (_inner as IDisposable)?.Dispose();
    }
}

/// <summary>
/// Копия исключения без токенов: тип, сообщение и стек исходного исключения после <see cref="TokenRedactor"/>
/// </summary>
public sealed class RedactedException : Exception
{
    private readonly string _text;

    /// <summary>Сделать очищенную копию</summary>
    public RedactedException(Exception original)
        : base(TokenRedactor.Redact(original.GetType().FullName + ": " + original.Message))
    {
        _text = TokenRedactor.Redact(original.ToString());
    }

    /// <inheritdoc />
    public override string? StackTrace => null;

    /// <inheritdoc />
    public override string ToString() => _text;
}
