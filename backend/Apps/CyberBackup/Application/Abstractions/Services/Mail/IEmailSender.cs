namespace Application.Abstractions.Services.Mail;

/// <summary>Отправка одного письма. Результат — Message-Id принятого SMTP-сервером письма.</summary>
public interface IEmailSender
{
    Task<string> SendAsync(string recipient, string subject, string text, CancellationToken cancellationToken);

    /// <summary>Отправить письмо с HTML и текстовой версией (multipart/alternative).</summary>
    Task<string> SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

/// <summary>Письмо с HTML и текстовой версией. HTML уже собран из шаблона с экранированными значениями.</summary>
public sealed record EmailMessage(string Recipient, string Subject, string HtmlBody, string TextBody);

/// <summary>Почта отключена или не настроена.</summary>
public sealed class EmailNotConfiguredException() : Exception("Отправка почты не настроена");

/// <summary>SMTP-сервер не подтвердил отправку письма.</summary>
public sealed class EmailDeliveryException(Exception inner) : Exception("Не удалось отправить письмо через SMTP", inner);
