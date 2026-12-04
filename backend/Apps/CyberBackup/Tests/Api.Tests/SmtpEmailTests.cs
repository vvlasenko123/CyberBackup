using System.Net;
using System.Net.Sockets;
using System.Text;
using Application.Abstractions.Services.Mail;
using Infrastructure.Mail;
using Microsoft.Extensions.Options;
using MimeKit;
using Xunit;

namespace Api.Tests;

public sealed class SmtpEmailTests
{
    [Fact]
    public async Task Sender_transmits_UTF8_message_with_configured_sender_and_message_id()
    {
        await using var smtp = new LocalSmtpServer();
        var sender = new SmtpEmailSender(Options.Create(Settings(smtp.Port)));
        var id = await sender.SendAsync("recipient@example.com", "Проверка CyberBackup", "Тестовая доставка", default);
        var message = await smtp.Message.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(id, message.MessageId);
        Assert.Equal("Проверка CyberBackup", message.Subject);
        Assert.Equal("Тестовая доставка", message.TextBody.TrimEnd());
        Assert.Equal("sender@example.com", ((MailboxAddress)message.From.Single()).Address);
        Assert.Equal("CyberBackup", ((MailboxAddress)message.From.Single()).Name);
        Assert.Equal("recipient@example.com", ((MailboxAddress)message.To.Single()).Address);
        Assert.Contains(smtp.Commands, line => line.StartsWith("MAIL FROM:<sender@example.com>"));
        Assert.Contains(smtp.Commands, line => line.StartsWith("RCPT TO:<recipient@example.com>"));
    }

    [Fact]
    public async Task Sender_transmits_HTML_and_text_alternatives()
    {
        await using var smtp = new LocalSmtpServer();
        // Запас по времени: в общем прогоне на загруженной машине 5 секунд не всегда хватает
        var sender = new SmtpEmailSender(Options.Create(Settings(smtp.Port, timeoutSeconds: 30)));
        var id = await sender.SendAsync(new EmailMessage("recipient@example.com", "Восстановление пароля",
            "<p>Ссылка &amp; кнопка</p>", "Ссылка и кнопка"), default);
        var message = await smtp.Message.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(id, message.MessageId);
        Assert.Equal("multipart/alternative", message.Body!.ContentType.MimeType);
        Assert.Equal("Ссылка и кнопка", message.TextBody!.TrimEnd());
        Assert.Equal("<p>Ссылка &amp; кнопка</p>", message.HtmlBody!.TrimEnd());
    }

    [Fact]
    public async Task Required_STARTTLS_never_falls_back_to_plaintext()
    {
        await using var smtp = new LocalSmtpServer();
        var sender = new SmtpEmailSender(Options.Create(Settings(smtp.Port, SmtpSecurity.StartTls)));
        await Assert.ThrowsAsync<EmailDeliveryException>(() => sender.SendAsync("recipient@example.com", "Test", "Body", default));
        Assert.DoesNotContain(smtp.Commands, x => x.StartsWith("MAIL FROM:"));
        Assert.False(smtp.Message.Task.IsCompleted);
    }

    [Fact]
    public async Task Rejected_recipient_is_not_reported_as_success()
    {
        await using var smtp = new LocalSmtpServer(rejectRecipient: true);
        var sender = new SmtpEmailSender(Options.Create(Settings(smtp.Port)));
        await Assert.ThrowsAsync<EmailDeliveryException>(() => sender.SendAsync("recipient@example.com", "Test", "Body", default));
        Assert.False(smtp.Message.Task.IsCompleted);
    }

    [Fact]
    public async Task Disabled_sender_does_not_open_an_SMTP_connection()
    {
        var sender = new SmtpEmailSender(Options.Create(new SmtpOptions()));
        await Assert.ThrowsAsync<EmailNotConfiguredException>(() => sender.SendAsync("recipient@example.com", "Test", "Body", default));
    }

    [Theory]
    [InlineData("valid", true)]
    [InlineData("disabled", true)]
    [InlineData("missing-password", false)]
    [InlineData("invalid-sender", false)]
    [InlineData("invalid-port", false)]
    [InlineData("invalid-timeout", false)]
    [InlineData("plaintext-gmail", false)]
    [InlineData("gmail-sender-mismatch", false)]
    public void Gmail_configuration_is_validated(string scenario, bool valid)
    {
        var options = new SmtpOptions {
            Enabled = scenario != "disabled",
            Host = "smtp.gmail.com",
            Port = scenario == "invalid-port" ? 0 : 587,
            Username = "sender@gmail.com",
            Password = scenario == "missing-password" ? "" : "test-app-password",
            FromAddress = scenario switch { "invalid-sender" => "broken", "gmail-sender-mismatch" => "other@gmail.com", _ => "sender@gmail.com" },
            TimeoutSeconds = scenario == "invalid-timeout" ? 0 : 30,
            Security = scenario == "plaintext-gmail" ? SmtpSecurity.None : SmtpSecurity.StartTls,
        };
        Assert.Equal(valid, options.Validate(null, options).Succeeded);
    }

    [Theory]
    [InlineData("mailpit", "", true)]
    [InlineData("localhost", "", true)]
    [InlineData("smtp.example.com", "", false)]
    [InlineData("mailpit", "user@example.com", false)]
    public void Plaintext_SMTP_is_limited_to_local_relays_without_credentials(string host, string username, bool valid)
    {
        var options = new SmtpOptions {
            Enabled = true, Host = host, Port = 1025, Security = SmtpSecurity.None,
            Username = username, Password = username.Length > 0 ? "secret" : "",
            FromAddress = "noreply@neolab.local",
        };
        Assert.Equal(valid, options.Validate(null, options).Succeeded);
    }

    private static SmtpOptions Settings(int port, SmtpSecurity security = SmtpSecurity.None, int timeoutSeconds = 5) => new() {
        Enabled = true, Host = "127.0.0.1", Port = port, Security = security,
        FromAddress = "sender@example.com", FromName = "CyberBackup", TimeoutSeconds = timeoutSeconds,
    };

    // A disposable local SMTP peer proves the real MailKit wire exchange without external credentials.
    private sealed class LocalSmtpServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _worker;
        private readonly bool _rejectRecipient;
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public List<string> Commands { get; } = [];
        public TaskCompletionSource<MimeMessage> Message { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public LocalSmtpServer(bool rejectRecipient = false)
        {
            _rejectRecipient = rejectRecipient;
            _listener.Start();
            _worker = Run();
        }
        private async Task Run()
        {
            using var client = await _listener.AcceptTcpClientAsync(_stop.Token);
            await using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
            await using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { NewLine = "\r\n", AutoFlush = true };
            await writer.WriteLineAsync("220 localhost SMTP test");
            while (await reader.ReadLineAsync(_stop.Token) is { } line) {
                Commands.Add(line);
                if (line.StartsWith("EHLO") || line.StartsWith("HELO")) await writer.WriteLineAsync("250 localhost");
                else if (line.StartsWith("RCPT TO:") && _rejectRecipient) await writer.WriteLineAsync("550 Recipient rejected");
                else if (line == "DATA") {
                    await writer.WriteLineAsync("354 Send message");
                    var data = new StringBuilder();
                    while (await reader.ReadLineAsync(_stop.Token) is { } part && part != ".")
                        data.Append(part.StartsWith("..") ? part[1..] : part).Append("\r\n");
                    using var bytes = new MemoryStream(Encoding.UTF8.GetBytes(data.ToString()));
                    var message = await MimeMessage.LoadAsync(bytes, _stop.Token);
                    await writer.WriteLineAsync("250 Message accepted");
                    Message.TrySetResult(message);
                }
                else if (line == "QUIT") { await writer.WriteLineAsync("221 Goodbye"); return; }
                else await writer.WriteLineAsync("250 OK");
            }
        }
        public async ValueTask DisposeAsync()
        {
            _stop.Cancel(); _listener.Stop();
            try { await _worker; } catch (OperationCanceledException) { } catch (IOException) { }
            _stop.Dispose();
        }
    }
}
