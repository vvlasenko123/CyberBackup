using Application.Abstractions.Services.Mail;
using Application.Observability;
using Domain.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Infrastructure.Mail;

/// <summary>
/// Фоновая отправка писем из очереди. На каждом экземпляре API работает свой обработчик: письма делятся между ними
/// через FOR UPDATE SKIP LOCKED. Пока SMTP отключён, очередь не разбирается — письма ждут, а письма с истёкшими
/// ссылками после включения отмечаются неотправленными без отправки
/// </summary>
public sealed class EmailOutboxWorker : BackgroundService
{
    /// <summary>Как часто обновлять метрику размера очереди (CB-11)</summary>
    private static readonly TimeSpan QueueSampleInterval = TimeSpan.FromSeconds(30);

    private readonly IServiceScopeFactory _scopes;
    private readonly IOptionsMonitor<SmtpOptions> _smtp;
    private readonly EmailOutboxOptions _options;
    private readonly ILogger<EmailOutboxWorker> _logger;

    public EmailOutboxWorker(
        IServiceScopeFactory scopes,
        IOptionsMonitor<SmtpOptions> smtp,
        IOptions<EmailOutboxOptions> options,
        ILogger<EmailOutboxWorker> logger)
    {
        _scopes = scopes;
        _smtp = smtp;
        _options = options.Value;
        _logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var pollInterval = TimeSpan.FromSeconds(_options.PollIntervalSeconds);
        var disabledLogged = false;
        var nextQueueSample = DateTimeOffset.MinValue;

        while (!stoppingToken.IsCancellationRequested)
        {
            var processed = 0;

            if (DateTimeOffset.UtcNow >= nextQueueSample)
            {
                nextQueueSample = DateTimeOffset.UtcNow + QueueSampleInterval;
                await SampleQueueAsync(stoppingToken);
            }

            if (!_smtp.CurrentValue.Enabled)
            {
                if (!disabledLogged)
                {
                    _logger.LogWarning("SMTP отключён (SmtpOptions__Enabled=false): письма остаются в очереди");
                    disabledLogged = true;
                }
            }
            else
            {
                disabledLogged = false;
                try
                {
                    using var scope = _scopes.CreateScope();
                    processed = await scope.ServiceProvider.GetRequiredService<EmailOutboxProcessor>()
                        .ProcessBatchAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    _logger.LogError(exception, "Ошибка обработки очереди писем");
                }
            }

            // Полная пачка — вероятно, в очереди есть ещё письма: следующий проход сразу
            if (processed < _options.BatchSize)
            {
                try
                {
                    await Task.Delay(pollInterval, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    // Размер очереди считается и при выключенном SMTP: именно тогда она растёт
    private async Task SampleQueueAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var queued = await scope.ServiceProvider.GetRequiredService<IEmailOutboxRepository>()
                .CountQueuedAsync(stoppingToken);
            CyberMetrics.SetOutboxQueued(queued);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // остановка приложения
        }
        catch (Exception exception)
        {
            _logger.LogDebug(exception, "Не удалось посчитать размер очереди писем");
        }
    }
}
