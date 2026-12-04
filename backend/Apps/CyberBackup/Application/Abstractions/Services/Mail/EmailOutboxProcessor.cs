using Application.Observability;
using Domain.Mail;
using Domain.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Application.Abstractions.Services.Mail;

/// <summary>
/// Один проход по очереди писем: взять пачку в аренду, отправить, отметить результат.
/// Ошибка отправки переносит письмо с экспоненциальной задержкой, после последней попытки письмо помечается
/// неотправленным. Письмо с истёкшей ссылкой не отправляется. В журнал попадают только маскированные адреса
/// </summary>
public sealed class EmailOutboxProcessor
{
    private const int MaxErrorLength = 200;

    private readonly IEmailOutboxRepository _outbox;
    private readonly IEmailSender _sender;
    private readonly EmailBodyProtector _protector;
    private readonly TimeProvider _time;
    private readonly EmailOutboxOptions _options;
    private readonly ILogger<EmailOutboxProcessor> _logger;

    public EmailOutboxProcessor(
        IEmailOutboxRepository outbox,
        IEmailSender sender,
        EmailBodyProtector protector,
        TimeProvider time,
        IOptions<EmailOutboxOptions> options,
        ILogger<EmailOutboxProcessor> logger)
    {
        _outbox = outbox;
        _sender = sender;
        _protector = protector;
        _time = time;
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>
    /// Обработать одну пачку
    /// </summary>
    /// <returns>Сколько писем было взято в работу</returns>
    public async Task<int> ProcessBatchAsync(CancellationToken cancellationToken)
    {
        var batch = await _outbox.ClaimAsync(
            _options.BatchSize,
            _time.GetUtcNow(),
            TimeSpan.FromSeconds(_options.LeaseSeconds),
            cancellationToken);

        foreach (var message in batch)
        {
            await ProcessAsync(message, cancellationToken);
        }

        return batch.Count;
    }

    private async Task ProcessAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var recipient = EmailMasking.Mask(message.Recipient);

        if (message.ExpiresAtUtc <= _time.GetUtcNow())
        {
            await _outbox.MarkFailedAsync(message.Id, message.LeaseId, _time.GetUtcNow(), "expired", cancellationToken);
            CyberMetrics.EmailProcessed(CyberMetrics.EmailResults.Expired);
            _logger.LogWarning("Письмо {OutboxId} ({Kind}) для {Recipient} не отправлено: ссылка истекла до отправки",
                message.Id, message.Kind, recipient);
            return;
        }

        if (!_protector.TryUnprotect(message.Id, message.HtmlBody, out var htmlBody)
            || !_protector.TryUnprotect(message.Id, message.TextBody, out var textBody))
        {
            // Ключ сменили или не задали: повтор не поможет, пользователь запросит ссылку заново
            await _outbox.MarkFailedAsync(message.Id, message.LeaseId, _time.GetUtcNow(), "undecryptable", cancellationToken);
            _logger.LogError("Письмо {OutboxId} ({Kind}) для {Recipient} не отправлено: тело не расшифровано " +
                             "(проверьте EmailOutboxOptions__BodyEncryptionKey)", message.Id, message.Kind, recipient);
            return;
        }

        try
        {
            await _sender.SendAsync(
                new EmailMessage(message.Recipient, message.Subject, htmlBody, textBody),
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Остановка приложения: письмо вернётся в очередь, когда истечёт аренда
            throw;
        }
        catch (Exception exception)
        {
            await HandleFailureAsync(message, recipient, exception, cancellationToken);
            return;
        }

        // Письмо уже принято SMTP-сервером: отметку делаем даже при остановке, чтобы не отправить его повторно
        await _outbox.MarkSentAsync(message.Id, message.LeaseId, _time.GetUtcNow(), CancellationToken.None);
        CyberMetrics.EmailProcessed(CyberMetrics.EmailResults.Sent);
        _logger.LogInformation("Письмо {OutboxId} ({Kind}) отправлено на {Recipient}, попытка {Attempt}",
            message.Id, message.Kind, recipient, message.Attempts);
    }

    private async Task HandleFailureAsync(
        OutboxMessage message,
        string recipient,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var error = Describe(exception);
        var now = _time.GetUtcNow();

        if (message.Attempts >= _options.MaxAttempts)
        {
            await _outbox.MarkFailedAsync(message.Id, message.LeaseId, now, error, cancellationToken);
            CyberMetrics.EmailProcessed(CyberMetrics.EmailResults.Failed);
            _logger.LogError("Письмо {OutboxId} ({Kind}) для {Recipient} не отправлено после {Attempt} попыток: {Error}",
                message.Id, message.Kind, recipient, message.Attempts, error);
            return;
        }

        var nextAttemptAt = now + RetryDelay(message.Attempts);
        await _outbox.ScheduleRetryAsync(message.Id, message.LeaseId, nextAttemptAt, error, cancellationToken);
        CyberMetrics.EmailProcessed(CyberMetrics.EmailResults.Retry);
        _logger.LogWarning(
            "Письмо {OutboxId} ({Kind}) для {Recipient}: попытка {Attempt} не удалась ({Error}), повтор в {NextAttemptAtUtc:O}",
            message.Id, message.Kind, recipient, message.Attempts, error, nextAttemptAt);
    }

    /// <summary>
    /// Задержка после попытки с номером <paramref name="attempt"/>: base, 2·base, 4·base, … не больше максимума
    /// </summary>
    public TimeSpan RetryDelay(int attempt)
    {
        var doublings = Math.Clamp(attempt - 1, 0, 30);
        var seconds = Math.Min(_options.BaseRetryDelaySeconds * Math.Pow(2, doublings), _options.MaxRetryDelaySeconds);
        return TimeSpan.FromSeconds(seconds);
    }

    /// <summary>
    /// Причина без текста исключения: ответы SMTP-сервера могут содержать адрес получателя
    /// </summary>
    private static string Describe(Exception exception)
    {
        var description = exception switch
        {
            EmailNotConfiguredException => "smtp_disabled",
            EmailDeliveryException { InnerException: { } inner } => "smtp_error:" + inner.GetType().Name,
            _ => exception.GetType().Name
        };

        return description.Length <= MaxErrorLength ? description : description[..MaxErrorLength];
    }
}
