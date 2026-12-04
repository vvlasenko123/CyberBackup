using Application.Abstractions.Services.Mail;
using Domain.Mail;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tests.Support;
using Xunit;

namespace Tests;

/// <summary>
/// Очередь писем: отправка, повторы с экспоненциальной задержкой, истёкшие ссылки, журналы без адресов (CB-20)
/// </summary>
public sealed class EmailOutboxTests
{
    private const string Secret = "secret-token-value";

    private readonly InMemoryAccountStore _store = new();
    private readonly FakeEmailSender _sender = new();
    private readonly TestClock _clock = new();
    private readonly ListLogger<EmailOutboxProcessor> _logger = new();
    private readonly EmailOutboxOptions _options = new() { MaxAttempts = 3, BaseRetryDelaySeconds = 30, MaxRetryDelaySeconds = 90 };

    private EmailOutboxProcessor Processor() => new(_store, _sender, new EmailBodyProtector(Options.Create(_options)), _clock,
        Options.Create(_options), _logger);

    private Guid Enqueue(string recipient = "student@urfu.ru", DateTimeOffset? expiresAt = null)
    {
        var id = Guid.NewGuid();
        _store.EnqueueAsync(recipient, new OutboxEmail(id, "password_reset", "Тема",
            $"<a href=\"https://x/#token={Secret}\">", $"https://x/#token={Secret}", _clock.GetUtcNow(),
            expiresAt ?? _clock.GetUtcNow().AddMinutes(30)), default).Wait();
        return id;
    }

    [Fact]
    public async Task Sends_queued_email_and_erases_its_body()
    {
        Enqueue();

        Assert.Equal(1, await Processor().ProcessBatchAsync(default));

        var sent = Assert.Single(_sender.Sent);
        Assert.Equal("student@urfu.ru", sent.Recipient);
        Assert.Contains(Secret, sent.HtmlBody);
        var row = Assert.Single(_store.Outbox);
        Assert.Equal("sent", row.Status);
        Assert.Equal(1, row.Attempts);
        Assert.Empty(row.HtmlBody);
        Assert.Empty(row.TextBody);
        Assert.Equal(0, await Processor().ProcessBatchAsync(default));
    }

    [Fact]
    public async Task Failed_delivery_is_retried_with_exponential_delay_then_marked_failed()
    {
        Enqueue(expiresAt: _clock.GetUtcNow().AddHours(1));
        _sender.FailNext = 10;
        var processor = Processor();

        await processor.ProcessBatchAsync(default);
        var row = _store.Outbox.Single();
        Assert.Equal("pending", row.Status);
        Assert.Equal(_clock.GetUtcNow().AddSeconds(30), row.NextAttemptAtUtc);
        Assert.Equal("smtp_error:IOException", row.LastError);

        Assert.Equal(0, await processor.ProcessBatchAsync(default));
        _clock.Advance(TimeSpan.FromSeconds(30));
        await processor.ProcessBatchAsync(default);
        Assert.Equal(_clock.GetUtcNow().AddSeconds(60), row.NextAttemptAtUtc);

        _clock.Advance(TimeSpan.FromSeconds(60));
        await processor.ProcessBatchAsync(default);
        Assert.Equal("failed", row.Status);
        Assert.Equal(3, row.Attempts);
        Assert.Empty(row.HtmlBody);
        Assert.Empty(_sender.Sent);
    }

    [Fact]
    public async Task Transient_failure_then_success_sends_once()
    {
        Enqueue();
        _sender.FailNext = 1;
        var processor = Processor();

        await processor.ProcessBatchAsync(default);
        _clock.Advance(TimeSpan.FromSeconds(30));
        await processor.ProcessBatchAsync(default);

        Assert.Single(_sender.Sent);
        Assert.Equal("sent", _store.Outbox.Single().Status);
        Assert.Equal(2, _store.Outbox.Single().Attempts);
    }

    [Fact]
    public async Task Email_with_expired_link_is_not_sent()
    {
        Enqueue(expiresAt: _clock.GetUtcNow().AddMinutes(1));
        _clock.Advance(TimeSpan.FromMinutes(1));

        await Processor().ProcessBatchAsync(default);

        Assert.Empty(_sender.Sent);
        Assert.Equal("failed", _store.Outbox.Single().Status);
        Assert.Equal("expired", _store.Outbox.Single().LastError);
    }

    [Fact]
    public async Task Abandoned_lease_becomes_available_again()
    {
        Enqueue();
        var claimed = await _store.ClaimAsync(10, _clock.GetUtcNow(), TimeSpan.FromSeconds(120), default);
        Assert.Single(claimed);

        Assert.Equal(0, await Processor().ProcessBatchAsync(default));
        _clock.Advance(TimeSpan.FromSeconds(120));
        Assert.Equal(1, await Processor().ProcessBatchAsync(default));
        Assert.False(await _store.MarkSentAsync(claimed[0].Id, claimed[0].LeaseId, _clock.GetUtcNow(), default));
        Assert.Single(_sender.Sent);
    }

    [Fact]
    public async Task Logs_contain_neither_address_nor_link()
    {
        Enqueue("ivan.petrov@urfu.ru");
        Enqueue("maria@urfu.ru");
        _sender.FailNext = 1;
        _sender.Failure = new EmailDeliveryException(new InvalidOperationException("550 ivan.petrov@urfu.ru unknown"));

        await Processor().ProcessBatchAsync(default);

        Assert.NotEmpty(_logger.Entries);
        Assert.All(_logger.Entries, entry =>
        {
            Assert.DoesNotContain("ivan.petrov", entry.Message);
            Assert.DoesNotContain("maria@", entry.Message);
            Assert.DoesNotContain(Secret, entry.Message);
        });
        Assert.Contains(_logger.Entries, x => x.Level == LogLevel.Warning && x.Message.Contains("i***@u***.ru"));
        Assert.DoesNotContain(_store.Outbox, x => x.LastError?.Contains('@') == true);
    }

    [Theory]
    [InlineData(1, 30)]
    [InlineData(2, 60)]
    [InlineData(3, 90)]
    [InlineData(20, 90)]
    public void Retry_delay_doubles_up_to_the_limit(int attempt, int seconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(seconds), Processor().RetryDelay(attempt));
    }

    [Theory]
    [InlineData("student@urfu.ru", "s***@u***.ru")]
    [InlineData("a@b", "a***@b***")]
    [InlineData("broken", "***")]
    [InlineData("", "***")]
    public void Addresses_are_masked(string email, string masked)
    {
        Assert.Equal(masked, EmailMasking.Mask(email));
    }
}
