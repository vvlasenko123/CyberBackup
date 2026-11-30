using Application.Abstractions.Services.Mail;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Utils;

namespace Infrastructure.Mail;

/// <summary>SMTP с обязательным TLS для внешних серверов; одно соединение на отправку.</summary>
public sealed class SmtpEmailSender(IOptions<SmtpOptions> options) : IEmailSender
{
    public async Task<string> SendAsync(string recipient, string subject, string text, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.Enabled) throw new EmailNotConfiguredException();
        using var message = new MimeMessage();
        message.From.Add(new MailboxAddress(settings.FromName, settings.FromAddress));
        message.To.Add(MailboxAddress.Parse(recipient));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = text };
        message.MessageId = MimeUtils.GenerateMessageId();
        message.Date = DateTimeOffset.UtcNow;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
        using var client = new SmtpClient { Timeout = settings.TimeoutSeconds * 1000 };
        var security = settings.Security switch {
            SmtpSecurity.StartTls => SecureSocketOptions.StartTls,
            SmtpSecurity.SslOnConnect => SecureSocketOptions.SslOnConnect,
            SmtpSecurity.None => SecureSocketOptions.None,
            _ => throw new InvalidOperationException("Неизвестный режим SMTP TLS"),
        };
        try {
            await client.ConnectAsync(settings.Host, settings.Port, security, timeout.Token);
            if (!string.IsNullOrEmpty(settings.Username))
                await client.AuthenticateAsync(settings.Username, settings.Password, timeout.Token);
            var result = await client.SendAsync(new SmtpSendRequest(message), timeout.Token);
            if (result.AcceptedRecipients.Count != 1)
                throw new InvalidOperationException("SMTP-сервер не принял получателя");
            // Dispose closes the connection. A failure after SMTP acceptance must not trigger a duplicate send.
            return message.MessageId;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception) { throw new EmailDeliveryException(exception); }
    }
}
