namespace Application.Abstractions.Services.Auth;

/// <summary>
/// Ключи счётчиков попыток ввода пароля: вход, смена пароля и сброс по ссылке должны совпадать посимвольно
/// </summary>
public static class PasswordAttemptKeys
{
    /// <summary>
    /// Вход по адресу (без учёта регистра)
    /// </summary>
    public static string Login(string email) => $"login:{email.Trim().ToLowerInvariant()}";

    /// <summary>
    /// Смена пароля в профиле
    /// </summary>
    public static string PasswordChange(Guid userId) => $"password-change:{userId}";
}
