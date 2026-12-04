using Microsoft.Extensions.Options;
using MimeKit;

namespace Infrastructure.Mail;

public enum SmtpSecurity { StartTls, SslOnConnect, None }

/// <summary>Настройки исходящей почты. Секреты задаются через окружение.</summary>
public sealed class SmtpOptions : IValidateOptions<SmtpOptions>
{
    public bool Enabled { get; init; }
    public string Host { get; init; } = "smtp.gmail.com";
    public int Port { get; init; } = 587;
    public SmtpSecurity Security { get; init; } = SmtpSecurity.StartTls;
    public string Username { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;
    public string FromAddress { get; init; } = string.Empty;
    public string FromName { get; init; } = "CyberBackup";
    public int TimeoutSeconds { get; init; } = 30;

    /// <summary>
    /// Хосты, где допустим SMTP без TLS: локальный компьютер и Mailpit из docker-compose.dev.yml (имя сервиса в сети compose)
    /// </summary>
    private static readonly HashSet<string> LocalRelayHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "localhost", "127.0.0.1", "::1", "mailpit"
    };

    public ValidateOptionsResult Validate(string? name, SmtpOptions options)
    {
        if (!options.Enabled) return ValidateOptionsResult.Success;
        if (string.IsNullOrWhiteSpace(options.Host) || options.Host.Any(char.IsWhiteSpace))
            return ValidateOptionsResult.Fail("Укажите SMTP_HOST без пробелов.");
        if (options.Port is < 1 or > 65535 || options.TimeoutSeconds is < 1 or > 300)
            return ValidateOptionsResult.Fail("Проверьте SMTP_PORT и SMTP_TIMEOUT_SECONDS (1–300).");
        if (!Enum.IsDefined(options.Security))
            return ValidateOptionsResult.Fail("SMTP_SECURITY должен быть StartTls, SslOnConnect или None.");
        if (!MailboxAddress.TryParse(options.FromAddress, out var from) || from.Address != options.FromAddress)
            return ValidateOptionsResult.Fail("Укажите корректный SMTP_FROM_ADDRESS.");
        if (string.IsNullOrWhiteSpace(options.Username) != string.IsNullOrWhiteSpace(options.Password))
            return ValidateOptionsResult.Fail("SMTP_USERNAME и SMTP_PASSWORD должны быть заданы вместе.");
        if (options.Security == SmtpSecurity.None &&
            (!LocalRelayHosts.Contains(options.Host) || !string.IsNullOrEmpty(options.Username)))
            return ValidateOptionsResult.Fail("SMTP без TLS разрешён только для локального тестового сервера без авторизации.");
        if (options.Host.Equals("smtp.gmail.com", StringComparison.OrdinalIgnoreCase) &&
            (string.IsNullOrWhiteSpace(options.Username) || options.FromAddress != options.Username))
            return ValidateOptionsResult.Fail("Для Gmail укажите SMTP_USERNAME и такой же SMTP_FROM_ADDRESS.");
        return ValidateOptionsResult.Success;
    }
}
