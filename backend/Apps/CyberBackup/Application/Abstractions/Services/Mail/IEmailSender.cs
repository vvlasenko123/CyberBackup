namespace Application.Abstractions.Services.Mail;

/// <summary>Отправка одного письма. Результат — Message-Id принятого SMTP-сервером письма.</summary>
public interface IEmailSender
{
    Task<string> SendAsync(string recipient, string subject, string text, CancellationToken cancellationToken);
}

/// <summary>Почта отключена или не настроена.</summary>
public sealed class EmailNotConfiguredException() : Exception("Отправка почты не настроена");

/// <summary>SMTP-сервер не подтвердил отправку письма.</summary>
public sealed class EmailDeliveryException(Exception inner) : Exception("Не удалось отправить письмо через SMTP", inner);
