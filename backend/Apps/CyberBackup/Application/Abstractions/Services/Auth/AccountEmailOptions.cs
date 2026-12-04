using Microsoft.Extensions.Options;

namespace Application.Abstractions.Services.Auth;

/// <summary>
/// Настройки писем учётной записи: публичный адрес фронта для ссылок, сроки ссылок и лимиты частоты.
/// Ссылки строятся только из <see cref="PublicAppUrl"/>, а не из заголовка Host запроса (защита от host header injection)
/// </summary>
public sealed class AccountEmailOptions : IValidateOptions<AccountEmailOptions>
{
    /// <summary>Публичный адрес фронтенда, например https://neolab.example.ru</summary>
    public string PublicAppUrl { get; init; } = "http://localhost:5173";

    /// <summary>Срок ссылки сброса пароля</summary>
    public int PasswordResetLifetimeMinutes { get; init; } = 30;

    /// <summary>Срок ссылки подтверждения адреса</summary>
    public int EmailConfirmationLifetimeHours { get; init; } = 48;

    /// <summary>Запросов восстановления на один адрес за час</summary>
    public int PasswordResetRequestsPerAddressPerHour { get; init; } = 3;

    /// <summary>Запросов восстановления с одного IP за час</summary>
    public int PasswordResetRequestsPerIpPerHour { get; init; } = 20;

    /// <summary>Проверок ссылок (сброс, подтверждение) с одного IP за час</summary>
    public int LinkChecksPerIpPerHour { get; init; } = 60;

    /// <summary>Повторных писем подтверждения одному пользователю за час</summary>
    public int ConfirmationResendsPerUserPerHour { get; init; } = 3;

    /// <summary>Нормализованный адрес фронта без завершающего «/»</summary>
    public string BaseUrl => PublicAppUrl.TrimEnd('/');

    public ValidateOptionsResult Validate(string? name, AccountEmailOptions options)
    {
        if (!Uri.TryCreate(options.PublicAppUrl, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")
            || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return ValidateOptionsResult.Fail("AccountEmailOptions__PublicAppUrl: абсолютный http(s)-адрес фронтенда без запроса и фрагмента.");
        }

        if (options.PasswordResetLifetimeMinutes is < 5 or > 24 * 60
            || options.EmailConfirmationLifetimeHours is < 1 or > 24 * 30)
        {
            return ValidateOptionsResult.Fail("AccountEmailOptions: срок ссылки сброса 5–1440 минут, подтверждения 1–720 часов.");
        }

        if (options.PasswordResetRequestsPerAddressPerHour < 1 || options.PasswordResetRequestsPerIpPerHour < 1
            || options.LinkChecksPerIpPerHour < 1 || options.ConfirmationResendsPerUserPerHour < 1)
        {
            return ValidateOptionsResult.Fail("AccountEmailOptions: лимиты частоты должны быть положительными.");
        }

        return ValidateOptionsResult.Success;
    }
}
