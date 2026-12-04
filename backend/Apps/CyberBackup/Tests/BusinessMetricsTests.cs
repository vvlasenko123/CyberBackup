using Application.Abstractions.Services.Mail;
using Application.Observability;
using Domain.Mail;
using Microsoft.Extensions.Options;
using Tests.Support;

namespace Tests;

/// <summary>
/// CB-11: бизнес-метрики очереди писем (сдачи флагов считает Api.Tests/FlagAttemptLimitTests)
/// </summary>
[Collection(MetricsCollection.Name)]
public sealed class BusinessMetricsTests
{
    [Fact]
    public async Task Outbox_processor_counts_sent_retry_and_expired_emails()
    {
        using var metrics = new MetricCapture();
        var store = new InMemoryAccountStore();
        var sender = new FakeEmailSender();
        var clock = new TestClock();
        var options = Options.Create(new EmailOutboxOptions { MaxAttempts = 3 });
        var processor = new EmailOutboxProcessor(store, sender, new EmailBodyProtector(options), clock,
            options, new ListLogger<EmailOutboxProcessor>());
        await store.EnqueueAsync("a@urfu.ru", Mail(clock, TimeSpan.FromMinutes(30)), default);
        await store.EnqueueAsync("b@urfu.ru", Mail(clock, TimeSpan.Zero), default);
        Assert.Equal(2, await store.CountQueuedAsync(default));

        await processor.ProcessBatchAsync(default);
        await store.EnqueueAsync("c@urfu.ru", Mail(clock, TimeSpan.FromMinutes(30)), default);
        sender.FailNext = 1;
        await processor.ProcessBatchAsync(default);

        Assert.Equal(1, metrics.Sum("cyber.email.sends", "result", CyberMetrics.EmailResults.Sent));
        Assert.Equal(1, metrics.Sum("cyber.email.sends", "result", CyberMetrics.EmailResults.Expired));
        Assert.Equal(1, metrics.Sum("cyber.email.sends", "result", CyberMetrics.EmailResults.Retry));
        Assert.Equal(1, await store.CountQueuedAsync(default));

        CyberMetrics.SetOutboxQueued(7);
        metrics.Observe();
        Assert.Contains(metrics.Of("cyber.email.outbox.queued"), x => x.Value == 7);
    }

    private static OutboxEmail Mail(TestClock clock, TimeSpan lifetime) =>
        new(Guid.NewGuid(), "password_reset", "Тема", "<p>x</p>", "x", clock.GetUtcNow(), clock.GetUtcNow() + lifetime);
}
