using Api.Auth;
using Application.Abstractions.Services.Mail;
using Domain.Mail;
using Infrastructure.Mail;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tests.Support;
using Xunit;

namespace Tests;

/// <summary>
/// Тела писем в очереди шифруются (EXTRA-SEC): одноразовая ссылка не лежит в БД открытым текстом до отправки
/// </summary>
public sealed class EmailBodyProtectionTests
{
    private const string Link = "https://neolab.example.ru/reset-password#token=AbCdEf0123456789";

    private static readonly string Key = Convert.ToBase64String(Enumerable.Range(1, 32).Select(x => (byte)x).ToArray());
    private static readonly string OtherKey = Convert.ToBase64String(new byte[32]);

    private readonly InMemoryAccountStore _store = new();
    private readonly FakeEmailSender _sender = new();
    private readonly TestClock _clock = new();
    private readonly ListLogger<EmailOutboxProcessor> _logger = new();

    private static EmailBodyProtector Protector(string key) =>
        new(Options.Create(new EmailOutboxOptions { BodyEncryptionKey = key }));

    private EmailOutboxProcessor Processor(string key) => new(_store, _sender, Protector(key), _clock,
        Options.Create(new EmailOutboxOptions { BodyEncryptionKey = key }), _logger);

    private Guid EnqueueProtected(string key)
    {
        var id = Guid.NewGuid();
        var protector = Protector(key);
        _store.EnqueueAsync("student@urfu.ru", new OutboxEmail(id, "password_reset", "Тема",
            protector.Protect(id, $"<a href=\"{Link}\">"), protector.Protect(id, Link), _clock.GetUtcNow(),
            _clock.GetUtcNow().AddMinutes(30)), default).Wait();
        return id;
    }

    [Fact]
    public void Protected_body_hides_the_link_and_round_trips()
    {
        var protector = Protector(Key);
        var id = Guid.NewGuid();

        var stored = protector.Protect(id, Link);

        Assert.StartsWith(EmailBodyProtector.FormatPrefix, stored);
        Assert.DoesNotContain("token=", stored);
        Assert.NotEqual(stored, protector.Protect(id, Link));
        Assert.True(protector.TryUnprotect(id, stored, out var body));
        Assert.Equal(Link, body);
    }

    [Fact]
    public void Body_cannot_be_moved_to_another_row_or_read_with_another_key()
    {
        var id = Guid.NewGuid();
        var stored = Protector(Key).Protect(id, Link);

        Assert.False(Protector(Key).TryUnprotect(Guid.NewGuid(), stored, out var moved));
        Assert.Empty(moved);
        Assert.False(Protector(OtherKey).TryUnprotect(id, stored, out _));
        Assert.False(Protector(string.Empty).TryUnprotect(id, stored, out _));
        Assert.False(Protector(Key).TryUnprotect(id, stored[..^4] + "AAAA", out _));
        Assert.False(Protector(Key).TryUnprotect(id, EmailBodyProtector.FormatPrefix + "not-base64!", out _));
    }

    [Fact]
    public void Without_key_bodies_stay_plain_and_old_plain_rows_are_still_readable()
    {
        var id = Guid.NewGuid();
        Assert.False(Protector(string.Empty).IsEnabled);
        Assert.Equal(Link, Protector(string.Empty).Protect(id, Link));
        Assert.True(Protector(Key).TryUnprotect(id, Link, out var legacy));
        Assert.Equal(Link, legacy);
        Assert.Equal(string.Empty, Protector(Key).Protect(id, string.Empty));
    }

    [Fact]
    public async Task Worker_sends_decrypted_body_and_erases_it()
    {
        EnqueueProtected(Key);

        Assert.Equal(1, await Processor(Key).ProcessBatchAsync(default));

        var sent = Assert.Single(_sender.Sent);
        Assert.Equal(Link, sent.TextBody);
        Assert.Contains(Link, sent.HtmlBody);
        Assert.Equal("sent", _store.Outbox.Single().Status);
        Assert.Empty(_store.Outbox.Single().TextBody);
    }

    [Fact]
    public async Task Body_encrypted_with_a_previous_key_is_marked_failed_without_sending()
    {
        EnqueueProtected(OtherKey);

        await Processor(Key).ProcessBatchAsync(default);

        Assert.Empty(_sender.Sent);
        var row = _store.Outbox.Single();
        Assert.Equal("failed", row.Status);
        Assert.Equal("undecryptable", row.LastError);
        Assert.Empty(row.TextBody);
        Assert.DoesNotContain(_logger.Entries, x => x.Message.Contains("student@urfu.ru"));
    }

    [Theory]
    [InlineData("short")]
    [InlineData("bm90LTMyLWJ5dGVz")]
    public void Malformed_key_fails_options_validation(string key)
    {
        var options = new EmailOutboxOptions { BodyEncryptionKey = key };
        Assert.False(options.Validate(null, options).Succeeded);
    }

    [Theory]
    [InlineData("Production", true, "", false)]
    [InlineData("Production", true, "key", true)]
    [InlineData("Production", false, "", true)]
    [InlineData("Development", true, "", true)]
    public void Production_with_mail_requires_the_key(string environment, bool smtp, string key, bool starts)
    {
        var logger = new ListLogger<EmailOutboxProductionValidator>();
        var validator = new EmailOutboxProductionValidator(new Env(environment),
            Options.Create(new SmtpOptions { Enabled = smtp }), logger);

        var result = validator.Validate(null, new EmailOutboxOptions { BodyEncryptionKey = key == "key" ? Key : key });

        Assert.Equal(starts, result.Succeeded);
        if (!starts)
        {
            Assert.Contains("EMAIL_OUTBOX_KEY", result.FailureMessage);
        }

        Assert.Equal(environment == "Production" && !smtp, logger.Entries.Any(x => x.Level == LogLevel.Warning));
    }

    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Api";
        public string ContentRootPath { get; set; } = "/";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
