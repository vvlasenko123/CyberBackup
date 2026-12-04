using Application.Abstractions.Services.Auth;
using Domain.Repositories;
using Microsoft.Extensions.Options;
using Tests.Support;
using Xunit;

namespace Tests;

/// <summary>
/// Фоновая очистка: пачки до исчерпания или лимита, сроки хранения
/// </summary>
public sealed class AuthHousekeepingTests
{
    private readonly TestClock _clock = new();

    [Fact]
    public async Task Purges_in_batches_until_a_partial_batch_with_retention_cutoffs()
    {
        var repository = new CountingRepository { RefreshTokensLeft = 25, UserTokensLeft = 3 };
        var service = new AuthHousekeepingService(repository, _clock,
            Options.Create(new AuthHousekeepingOptions { BatchSize = 10, ExpiredTokenRetentionHours = 24, EmailRetentionDays = 30 }),
            new ListLogger<AuthHousekeepingService>());

        var result = await service.RunOnceAsync(default);

        Assert.Equal(new AuthHousekeepingResult(25, 3, 0, 0), result);
        Assert.Equal(3, repository.RefreshCalls);
        Assert.Equal(1, repository.UserTokenCalls);
        Assert.Equal(_clock.GetUtcNow().AddHours(-24), repository.TokenCutoff);
        Assert.Equal(_clock.GetUtcNow().AddDays(-30), repository.EmailCutoff);
        Assert.Equal(_clock.GetUtcNow().AddDays(-1), repository.CounterCutoff);
    }

    [Fact]
    public async Task One_run_is_capped_so_the_database_is_not_held_for_long()
    {
        var repository = new CountingRepository { RefreshTokensLeft = 1_000_000 };
        var service = new AuthHousekeepingService(repository, _clock,
            Options.Create(new AuthHousekeepingOptions { BatchSize = 100, MaxBatchesPerRun = 5 }),
            new ListLogger<AuthHousekeepingService>());

        var result = await service.RunOnceAsync(default);

        Assert.Equal(500, result.RefreshTokens);
        Assert.Equal(5, repository.RefreshCalls);
    }

    private sealed class CountingRepository : IAuthHousekeepingRepository
    {
        public int RefreshTokensLeft { get; set; }
        public int UserTokensLeft { get; set; }
        public int RefreshCalls { get; private set; }
        public int UserTokenCalls { get; private set; }
        public DateTimeOffset TokenCutoff { get; private set; }
        public DateTimeOffset EmailCutoff { get; private set; }
        public DateTimeOffset CounterCutoff { get; private set; }

        public Task<int> PurgeRefreshTokensAsync(DateTimeOffset cutoffUtc, int batchSize, CancellationToken cancellationToken)
        {
            RefreshCalls++;
            TokenCutoff = cutoffUtc;
            var deleted = Math.Min(batchSize, RefreshTokensLeft);
            RefreshTokensLeft -= deleted;
            return Task.FromResult(deleted);
        }

        public Task<int> PurgeUserActionTokensAsync(DateTimeOffset cutoffUtc, int batchSize, CancellationToken cancellationToken)
        {
            UserTokenCalls++;
            var deleted = Math.Min(batchSize, UserTokensLeft);
            UserTokensLeft -= deleted;
            return Task.FromResult(deleted);
        }

        public Task<int> PurgeFinishedEmailsAsync(DateTimeOffset cutoffUtc, int batchSize, CancellationToken cancellationToken)
        {
            EmailCutoff = cutoffUtc;
            return Task.FromResult(0);
        }

        public Task<int> PurgeRateLimitCountersAsync(DateTimeOffset cutoffUtc, int batchSize, CancellationToken cancellationToken)
        {
            CounterCutoff = cutoffUtc;
            return Task.FromResult(0);
        }
    }
}
