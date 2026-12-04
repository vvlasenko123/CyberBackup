using System.Security.Cryptography;
using System.Text;

namespace Application.Abstractions.Services.Auth;

/// <summary>
/// Одноразовые токены для ссылок из писем: 32 байта из CSPRNG в base64url, в базе — только SHA-256
/// </summary>
public static class AccountTokens
{
    private const int TokenBytes = 32;

    /// <summary>Длина токена в base64url без выравнивания</summary>
    public const int TokenLength = 43;

    /// <summary>
    /// Создать токен и его хэш
    /// </summary>
    public static (string Token, string Hash) Create()
    {
        var token = Base64UrlEncode(RandomNumberGenerator.GetBytes(TokenBytes));
        return (token, Hash(token));
    }

    /// <summary>
    /// SHA-256 токена в нижнем регистре hex
    /// </summary>
    public static string Hash(string token)
    {
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(token)));
    }

    /// <summary>
    /// Похоже ли значение на наш токен; иначе в базу не ходим
    /// </summary>
    public static bool IsWellFormed(string? token)
    {
        return token is { Length: TokenLength } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    }

    private static string Base64UrlEncode(byte[] bytes)
    {
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
