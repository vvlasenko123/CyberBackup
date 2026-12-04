namespace Application.Abstractions.Services.Auth;

/// <summary>
/// Политика нового пароля при восстановлении (макет CB-20, стр. 30, 33: не менее 8 символов).
/// Верхняя граница защищает bcrypt: он учитывает только первые 72 байта
/// </summary>
public static class PasswordPolicy
{
    public const int MinLength = 8;
    public const int MaxLength = 128;

    public static bool IsSatisfiedBy(string? password)
    {
        return password is not null
            && password.Length is >= MinLength and <= MaxLength
            && !string.IsNullOrWhiteSpace(password);
    }
}
