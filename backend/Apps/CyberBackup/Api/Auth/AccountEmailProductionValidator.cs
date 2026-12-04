using System.Net;
using Application.Abstractions.Services.Auth;
using Infrastructure.Mail;
using Microsoft.Extensions.Options;

namespace Api.Auth;

/// <summary>
/// Проверка адреса ссылок в письмах при старте в Production. Если не задать
/// <c>AccountEmailOptions__PublicAppUrl</c>, ссылки сброса пароля и подтверждения уходят на
/// <c>http://localhost:5173</c> — пользователь получает нерабочее письмо, а одноразовый токен — по http.
/// Решение: при включённой почте (<c>SmtpOptions__Enabled=true</c>) такой старт прерывается понятной ошибкой;
/// при выключенной почте письма никуда не уходят, и деплой без почты не должен падать — пишется предупреждение,
/// а включить почту без исправленного адреса уже не получится
/// </summary>
public sealed class AccountEmailProductionValidator(
    IHostEnvironment environment,
    IOptions<SmtpOptions> smtp,
    ILogger<AccountEmailProductionValidator> logger) : IValidateOptions<AccountEmailOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, AccountEmailOptions options)
    {
        if (!environment.IsProduction() || Problem(options.PublicAppUrl) is not { } problem)
        {
            return ValidateOptionsResult.Success;
        }

        var message = $"AccountEmailOptions__PublicAppUrl ({options.PublicAppUrl}) {problem}. " +
                      "Задайте публичный HTTPS-адрес фронтенда (PUBLIC_APP_URL в env-файле, по умолчанию — CYBER_CORS_ORIGIN).";

        if (smtp.Value.Enabled)
        {
            return ValidateOptionsResult.Fail(message + " Почта включена, поэтому запуск остановлен.");
        }

        logger.LogWarning("{Message} Почта выключена, письма не отправляются.", message);
        return ValidateOptionsResult.Success;
    }

    /// <summary>
    /// Что не так с адресом для production, или <c>null</c>
    /// </summary>
    public static string? Problem(string? publicAppUrl)
    {
        if (!Uri.TryCreate(publicAppUrl, UriKind.Absolute, out var uri))
        {
            return "не задан";
        }

        if (uri.IsLoopback || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(uri.Host, out var ip) && (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any))))
        {
            return "указывает на локальную машину";
        }

        return uri.Scheme == Uri.UriSchemeHttps ? null : "не HTTPS: токен из ссылки ушёл бы открытым текстом";
    }
}
