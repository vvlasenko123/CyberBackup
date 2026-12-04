using Microsoft.Extensions.Options;

namespace Api.Auth;

/// <summary>
/// Атрибуты auth-cookie. По умолчанию Secure + SameSite=None (фронт и API на разных origin по HTTPS).
/// Для dev-стенда по http допускается Secure=false + SameSite=Lax — только в окружении Development
/// </summary>
public sealed class AuthCookieOptions
{
    /// <summary>
    /// Передавать cookie только по HTTPS
    /// </summary>
    public bool Secure { get; init; } = true;

    /// <summary>
    /// Политика SameSite: None, Lax или Strict
    /// </summary>
    public SameSiteMode SameSite { get; init; } = SameSiteMode.None;

    /// <summary>
    /// Настройки cookie с заданным сроком; без срока — для удаления
    /// </summary>
    public CookieOptions Create(DateTimeOffset? expiresAtUtc = null) => new()
    {
        HttpOnly = true,
        Secure = Secure,
        SameSite = SameSite,
        IsEssential = true,
        Path = "/",
        Expires = expiresAtUtc
    };
}

/// <summary>
/// Проверка атрибутов auth-cookie при старте: без Secure — только в Development, SameSite=None требует Secure
/// </summary>
public sealed class AuthCookieOptionsValidator(IHostEnvironment environment) : IValidateOptions<AuthCookieOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, AuthCookieOptions options)
    {
        if (options.SameSite is not (SameSiteMode.None or SameSiteMode.Lax or SameSiteMode.Strict))
        {
            return ValidateOptionsResult.Fail("AuthCookieOptions__SameSite: None, Lax или Strict.");
        }

        if (!options.Secure && options.SameSite == SameSiteMode.None)
        {
            return ValidateOptionsResult.Fail("AuthCookieOptions: SameSite=None браузеры принимают только вместе с Secure=true.");
        }

        if (!options.Secure && !environment.IsDevelopment())
        {
            return ValidateOptionsResult.Fail(
                "AuthCookieOptions__Secure=false допустим только в Development (http dev-стенд); в остальных окружениях cookie передаются только по HTTPS.");
        }

        return ValidateOptionsResult.Success;
    }
}
