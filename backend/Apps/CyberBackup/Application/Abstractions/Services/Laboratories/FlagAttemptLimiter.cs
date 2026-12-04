using Application.Abstractions.Services.Laboratories.Contracts;
using Application.DTO.Laboratories;
using Microsoft.Extensions.Options;

namespace Application.Abstractions.Services.Laboratories;

/// <inheritdoc />
public sealed class FlagAttemptLimiter : IFlagAttemptLimiter
{
    private readonly TimeProvider _timeProvider;
    private readonly FlagAttemptOptions _options;

    public FlagAttemptLimiter(IOptions<FlagAttemptOptions> options, TimeProvider timeProvider)
    {
        _options = options.Value;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public FlagAttemptWindow CurrentWindow()
    {
        var now = _timeProvider.GetUtcNow();
        var result = new FlagAttemptWindow(now, now - _options.Window, _options.MaxFailedAttempts);

        return result;
    }

    /// <inheritdoc />
    public FlagAttemptStatus Evaluate(FlagAttemptHistory history, DateTimeOffset nowUtc)
    {
        if (history.IsSolved)
        {
            return new FlagAttemptStatus { MaxAttempts = _options.MaxFailedAttempts };
        }

        var since = nowUtc - _options.Window;
        var failures = history.RecentFailedAttemptsUtc
            .Where(x => x > since)
            .OrderDescending()
            .ToList();

        if (failures.Count < _options.MaxFailedAttempts)
        {
            return new FlagAttemptStatus
            {
                MaxAttempts = _options.MaxFailedAttempts,
                RemainingAttempts = _options.MaxFailedAttempts - failures.Count
            };
        }

        // Блокировка снимается, когда из окна выйдет попытка, после которой их стало ровно столько, сколько лимит
        var unlockAt = failures[_options.MaxFailedAttempts - 1] + _options.Window;

        var result = new FlagAttemptStatus
        {
            MaxAttempts = _options.MaxFailedAttempts,
            RemainingAttempts = 0,
            IsLocked = true,
            RetryAfterSeconds = Math.Max(1, (int)Math.Ceiling((unlockAt - nowUtc).TotalSeconds)),
            UnlockAtUtc = unlockAt
        };

        return result;
    }
}
