using Application.Abstractions.Services.Auth;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Infrastructure.Auth.Services;

/// <summary>
/// Периодический запуск <see cref="AuthHousekeepingService"/>
/// </summary>
public sealed class AuthHousekeepingWorker : BackgroundService
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(1);

    private readonly IServiceScopeFactory _scopes;
    private readonly AuthHousekeepingOptions _options;
    private readonly ILogger<AuthHousekeepingWorker> _logger;

    public AuthHousekeepingWorker(
        IServiceScopeFactory scopes,
        IOptions<AuthHousekeepingOptions> options,
        ILogger<AuthHousekeepingWorker> logger)
    {
        _scopes = scopes;
        _options = options.Value;
        _logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Не нагружаем базу в момент старта вместе с миграциями и сидом
            await Task.Delay(StartupDelay, stoppingToken);

            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(_options.IntervalMinutes));
            do
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<AuthHousekeepingService>().RunOnceAsync(stoppingToken);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogError(exception, "Ошибка фоновой очистки токенов и писем");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
