using Application.Abstractions.Services.Laboratories;
using Application.DTO.Laboratories;
using Microsoft.Extensions.Options;
using Tests.Support;

namespace Tests;

/// <summary>
/// Лимит попыток сдачи флага: 10 неверных за скользящие 15 минут, после верного флага лимит не действует
/// </summary>
public sealed class FlagAttemptLimiterTests
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    private readonly ManualTimeProvider _time = new();
    private readonly FlagAttemptLimiter _limiter;

    public FlagAttemptLimiterTests()
    {
        _limiter = new FlagAttemptLimiter(Options.Create(new FlagAttemptOptions()), _time);
    }

    [Fact]
    public void Defaults_match_the_policy()
    {
        var options = new FlagAttemptOptions();

        Assert.Equal(10, options.MaxFailedAttempts);
        Assert.Equal(Window, options.Window);
        Assert.True(options.Validate(null, options).Succeeded);
    }

    [Theory]
    [InlineData(0, 900)]
    [InlineData(1001, 900)]
    [InlineData(10, 0)]
    [InlineData(10, 86401)]
    public void Invalid_options_are_rejected(int maxAttempts, int windowSeconds)
    {
        var options = new FlagAttemptOptions
        {
            MaxFailedAttempts = maxAttempts,
            Window = TimeSpan.FromSeconds(windowSeconds)
        };

        Assert.True(options.Validate(null, options).Failed);
    }

    [Fact]
    public void Current_window_starts_fifteen_minutes_ago()
    {
        var window = _limiter.CurrentWindow();

        Assert.Equal(_time.GetUtcNow(), window.NowUtc);
        Assert.Equal(_time.GetUtcNow() - Window, window.SinceUtc);
        Assert.Equal(10, window.MaxFailedAttempts);
    }

    [Fact]
    public void Without_attempts_all_ten_are_available()
    {
        var status = _limiter.Evaluate(FlagAttemptHistory.Empty, _time.GetUtcNow());

        Assert.Equal(10, status.MaxAttempts);
        Assert.Equal(10, status.RemainingAttempts);
        Assert.False(status.IsLocked);
        Assert.Null(status.RetryAfterSeconds);
        Assert.Null(status.UnlockAtUtc);
    }

    [Fact]
    public void Ninth_failure_leaves_one_attempt_and_tenth_locks_until_the_oldest_leaves_the_window()
    {
        var start = _time.GetUtcNow();
        var history = Failures(9, TimeSpan.FromSeconds(10));
        var now = start + TimeSpan.FromSeconds(90);

        var beforeLast = _limiter.Evaluate(history, now);
        var afterLast = _limiter.Evaluate(history.WithFailedAttempt(now), now);

        Assert.Equal(1, beforeLast.RemainingAttempts);
        Assert.False(beforeLast.IsLocked);
        Assert.Equal(0, afterLast.RemainingAttempts);
        Assert.True(afterLast.IsLocked);
        Assert.Equal(start + Window, afterLast.UnlockAtUtc);
        Assert.Equal(810, afterLast.RetryAfterSeconds);
    }

    [Fact]
    public void Window_is_sliding_one_attempt_returns_when_the_oldest_expires()
    {
        var start = _time.GetUtcNow();
        var history = Failures(10, TimeSpan.FromMinutes(1));

        var justBefore = _limiter.Evaluate(history, start + Window - TimeSpan.FromMilliseconds(1));
        var atExpiry = _limiter.Evaluate(history, start + Window);
        var afterAll = _limiter.Evaluate(history, start + Window + TimeSpan.FromMinutes(9));

        Assert.True(justBefore.IsLocked);
        Assert.Equal(1, justBefore.RetryAfterSeconds);
        Assert.False(atExpiry.IsLocked);
        Assert.Equal(1, atExpiry.RemainingAttempts);
        Assert.Equal(10, afterAll.RemainingAttempts);
    }

    [Fact]
    public void Lowered_limit_unlocks_only_when_enough_attempts_leave_the_window()
    {
        var limiter = new FlagAttemptLimiter(Options.Create(new FlagAttemptOptions { MaxFailedAttempts = 3 }), _time);
        var start = _time.GetUtcNow();
        var history = Failures(5, TimeSpan.FromMinutes(1));

        var status = limiter.Evaluate(history, start + TimeSpan.FromMinutes(5));

        Assert.True(status.IsLocked);
        Assert.Equal(start + TimeSpan.FromMinutes(2) + Window, status.UnlockAtUtc);
    }

    [Fact]
    public void Solved_laboratory_is_not_limited_even_after_many_failures()
    {
        var history = Failures(10, TimeSpan.FromSeconds(1)) with { IsSolved = true };

        var status = _limiter.Evaluate(history, _time.GetUtcNow() + TimeSpan.FromSeconds(20));

        Assert.False(status.IsLocked);
        Assert.Null(status.RemainingAttempts);
        Assert.Null(status.RetryAfterSeconds);
    }

    [Fact]
    public void Exceeded_exception_carries_retry_time_and_readable_message()
    {
        var status = _limiter.Evaluate(Failures(10, TimeSpan.Zero), _time.GetUtcNow());

        var exception = new FlagAttemptsExceededException(status);

        Assert.Equal(900, exception.RetryAfterSeconds);
        Assert.Equal(_time.GetUtcNow() + Window, exception.UnlockAtUtc);
        Assert.Equal("Слишком много неверных попыток. Повторите через 15 мин", exception.Message);
        Assert.Throws<ArgumentException>(() => new FlagAttemptsExceededException(
            _limiter.Evaluate(FlagAttemptHistory.Empty, _time.GetUtcNow())));
    }

    private FlagAttemptHistory Failures(int count, TimeSpan step)
    {
        var start = _time.GetUtcNow();
        var times = Enumerable.Range(0, count)
            .Select(i => start + step * i)
            .OrderDescending()
            .ToList();

        return new FlagAttemptHistory(false, times);
    }
}
