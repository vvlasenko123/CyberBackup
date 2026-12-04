using Application.Abstractions.Services.Mail;
using Infrastructure.Mail;
using Microsoft.Extensions.Options;

namespace Api.Auth;

/// <summary>
/// В Production тела писем в очереди должны шифроваться: до отправки в них лежит одноразовая ссылка сброса пароля.
/// С включённой почтой запуск без <c>EmailOutboxOptions__BodyEncryptionKey</c> останавливается, без почты —
/// предупреждение (писем с рабочими ссылками нет, деплой без SMTP не падает)
/// </summary>
public sealed class EmailOutboxProductionValidator(
    IHostEnvironment environment,
    IOptions<SmtpOptions> smtp,
    ILogger<EmailOutboxProductionValidator> logger) : IValidateOptions<EmailOutboxOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, EmailOutboxOptions options)
    {
        if (!environment.IsProduction() || EmailOutboxOptions.TryDecodeKey(options.BodyEncryptionKey) is not null)
        {
            return ValidateOptionsResult.Success;
        }

        const string message = "EmailOutboxOptions__BodyEncryptionKey не задан: ссылки из писем хранились бы в БД " +
                               "открытым текстом до отправки. Задайте EMAIL_OUTBOX_KEY (Base64, 32 байта: openssl rand -base64 32).";

        if (smtp.Value.Enabled)
        {
            return ValidateOptionsResult.Fail(message + " Почта включена, поэтому запуск остановлен.");
        }

        logger.LogWarning("{Message} Почта выключена, письма не отправляются.", message);
        return ValidateOptionsResult.Success;
    }
}
