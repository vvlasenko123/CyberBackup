using Domain.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Application.Abstractions.Services.Auth;

/// <summary>
/// Настройки фоновой очистки
/// </summary>
public sealed class AuthHousekeepingOptions : IValidateOptions<AuthHousekeepingOptions>
{
    /// <summary>Как часто запускать очистку</summary>
    public int IntervalMinutes { get; init; } = 60;

    /// <summary>Строк за один DELETE</summary>
    public int BatchSize { get; init; } = 1000;

    /// <summary>Не больше стольких пачек каждой таблицы за запуск, чтобы не занимать базу надолго</summary>
    public int MaxBatchesPerRun { get; init; } = 50;

    /// <summary>Сколько хранить истёкшие токены (разбор инцидентов, повторное предъявление)</summary>
    public int ExpiredTokenRetentionHours { get; init; } = 24;

    /// <summary>Сколько хранить историю отправленных писем</summary>
    public int EmailRetentionDays { get; init; } = 30;

    public ValidateOptionsResult Validate(string? name, AuthHousekeepingOptions options)
    {
        return options is { IntervalMinutes: >= 1, BatchSize: >= 1 and <= 100_000, MaxBatchesPerRun: >= 1,
            ExpiredTokenRetentionHours: >= 0, EmailRetentionDays: >= 1 }
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("AuthHousekeepingOptions: проверьте интервал, размер пачки и сроки хранения.");
    }
}

/// <summary>
/// Итог одного запуска очистки
/// </summary>
public sealed record AuthHousekeepingResult(int RefreshTokens, int UserActionTokens, int Emails, int RateLimitCounters);

/// <summary>
/// Удаляет пачками истёкшие refresh-токены, использованные и истёкшие ссылки из писем, старую историю писем и счётчики
/// </summary>
public sealed class AuthHousekeepingService
{
    private readonly IAuthHousekeepingRepository _repository;
    private readonly TimeProvider _time;
    private readonly AuthHousekeepingOptions _options;
    private readonly ILogger<AuthHousekeepingService> _logger;

    public AuthHousekeepingService(
        IAuthHousekeepingRepository repository,
        TimeProvider time,
        IOptions<AuthHousekeepingOptions> options,
        ILogger<AuthHousekeepingService> logger)
    {
        _repository = repository;
        _time = time;
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>
    /// Один запуск очистки
    /// </summary>
    public async Task<AuthHousekeepingResult> RunOnceAsync(CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        var tokenCutoff = now - TimeSpan.FromHours(_options.ExpiredTokenRetentionHours);

        var result = new AuthHousekeepingResult(
            await PurgeAsync(_repository.PurgeRefreshTokensAsync, tokenCutoff, cancellationToken),
            await PurgeAsync(_repository.PurgeUserActionTokensAsync, tokenCutoff, cancellationToken),
            await PurgeAsync(_repository.PurgeFinishedEmailsAsync, now - TimeSpan.FromDays(_options.EmailRetentionDays),
                cancellationToken),
            // Самое длинное окно лимита — час; сутки с запасом
            await PurgeAsync(_repository.PurgeRateLimitCountersAsync, now - TimeSpan.FromDays(1), cancellationToken));

        if (result != new AuthHousekeepingResult(0, 0, 0, 0))
        {
            _logger.LogInformation(
                "Очистка: refresh-токенов {RefreshTokens}, ссылок из писем {UserActionTokens}, писем {Emails}, счётчиков {RateLimitCounters}",
                result.RefreshTokens, result.UserActionTokens, result.Emails, result.RateLimitCounters);
        }

        return result;
    }

    private async Task<int> PurgeAsync(
        Func<DateTimeOffset, int, CancellationToken, Task<int>> purge,
        DateTimeOffset cutoff,
        CancellationToken cancellationToken)
    {
        var total = 0;
        for (var batch = 0; batch < _options.MaxBatchesPerRun; batch++)
        {
            var deleted = await purge(cutoff, _options.BatchSize, cancellationToken);
            total += deleted;
            if (deleted < _options.BatchSize)
            {
                break;
            }
        }

        return total;
    }
}
