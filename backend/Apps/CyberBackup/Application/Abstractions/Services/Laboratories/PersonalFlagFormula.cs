using System.Security.Cryptography;
using System.Text;

namespace Application.Abstractions.Services.Laboratories;

/// <summary>
/// Формула персонального флага (CB-18). Эталон для стендов — <c>backend/docs/PERSONAL_FLAGS.md</c>,
/// тестовые векторы там и в <c>Tests/PersonalFlagFormulaTests.cs</c> совпадают.
/// <list type="number">
/// <item>Ключ стенда = hex(HMAC-SHA256(серверный ключ, UTF-8 "labId:studentId")), GUID в нижнем регистре через дефисы.</item>
/// <item>Флаг = шаблон, в котором <c>%s</c> заменён первыми 16 hex-символами
/// HMAC-SHA256(UTF-8 секрета работы, UTF-8 ключа стенда).</item>
/// </list>
/// </summary>
public static class PersonalFlagFormula
{
    /// <summary>
    /// Плейсхолдер в шаблоне
    /// </summary>
    public const string Placeholder = "%s";

    /// <summary>
    /// Шаблон по умолчанию
    /// </summary>
    public const string DefaultTemplate = "NEO{%s}";

    /// <summary>
    /// Сколько hex-символов HMAC подставляется в шаблон
    /// </summary>
    public const int DigestLength = 16;

    /// <summary>
    /// Минимальная длина шаблона вместе с плейсхолдером
    /// </summary>
    public const int MinTemplateLength = 2;

    /// <summary>
    /// Максимальная длина шаблона вместе с плейсхолдером
    /// </summary>
    public const int MaxTemplateLength = 100;

    /// <summary>
    /// Символы, допустимые в шаблоне вне плейсхолдера: латиница, цифры и знаки, безопасные для командной строки стенда
    /// </summary>
    public const string AllowedTemplateSymbols = "_-{}[]():.@#!+=/";

    /// <summary>
    /// Длина секрета работы в байтах (CSPRNG); в виде hex — 64 символа
    /// </summary>
    public const int SecretBytes = 32;

    /// <summary>
    /// Ключ стенда студента: hex(HMAC-SHA256(serverKey, "labId:studentId"))
    /// </summary>
    public static string StandKey(ReadOnlySpan<byte> serverKey, Guid laboratoryId, Guid studentId)
    {
        var message = Encoding.UTF8.GetBytes($"{laboratoryId:D}:{studentId:D}");
        var result = Convert.ToHexStringLower(HMACSHA256.HashData(serverKey, message));

        return result;
    }

    /// <summary>
    /// Персональная часть флага: первые 16 hex-символов HMAC-SHA256(секрет работы, ключ стенда)
    /// </summary>
    public static string Digest(string laboratorySecret, string standKey)
    {
        var mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(laboratorySecret), Encoding.UTF8.GetBytes(standKey));
        var result = Convert.ToHexStringLower(mac)[..DigestLength];

        return result;
    }

    /// <summary>
    /// Ожидаемый флаг: шаблон с подстановкой <see cref="Digest"/>
    /// </summary>
    public static string ExpectedFlag(string template, string laboratorySecret, string standKey)
    {
        var result = template.Replace(Placeholder, Digest(laboratorySecret, standKey), StringComparison.Ordinal);

        return result;
    }

    /// <summary>
    /// Новый секрет работы: 32 байта из CSPRNG в hex
    /// </summary>
    public static string NewSecret()
    {
        var result = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(SecretBytes));

        return result;
    }

    /// <summary>
    /// Шаблон корректен: длина 2–100, ровно один <c>%s</c>, остальные символы — латиница, цифры и <see cref="AllowedTemplateSymbols"/>
    /// </summary>
    public static bool IsValidTemplate(string? template)
    {
        if (template is null || template.Length is < MinTemplateLength or > MaxTemplateLength)
        {
            return false;
        }

        var placeholderAt = template.IndexOf(Placeholder, StringComparison.Ordinal);

        if (placeholderAt < 0 || template.IndexOf(Placeholder, placeholderAt + 1, StringComparison.Ordinal) >= 0)
        {
            return false;
        }

        var rest = string.Concat(template.AsSpan(0, placeholderAt), template.AsSpan(placeholderAt + Placeholder.Length));
        var result = rest.All(x => char.IsAsciiLetterOrDigit(x) || AllowedTemplateSymbols.Contains(x));

        return result;
    }

    /// <summary>
    /// Достать персональную часть из присланного значения, если оно по форме совпадает с шаблоном
    /// </summary>
    public static bool TryExtractDigest(string template, string submitted, out string digest)
    {
        digest = string.Empty;
        var placeholderAt = template.IndexOf(Placeholder, StringComparison.Ordinal);

        if (placeholderAt < 0)
        {
            return false;
        }

        var prefix = template[..placeholderAt];
        var suffix = template[(placeholderAt + Placeholder.Length)..];

        if (submitted.Length != prefix.Length + DigestLength + suffix.Length
            || !submitted.StartsWith(prefix, StringComparison.Ordinal)
            || !submitted.EndsWith(suffix, StringComparison.Ordinal))
        {
            return false;
        }

        var candidate = submitted.Substring(prefix.Length, DigestLength);

        if (!candidate.All(x => char.IsAsciiDigit(x) || x is >= 'a' and <= 'f'))
        {
            return false;
        }

        digest = candidate;

        return true;
    }

    /// <summary>
    /// Сравнение за постоянное время, не зависящее ни от длины, ни от совпавшего префикса: сравниваются SHA-256 значений
    /// </summary>
    public static bool FixedTimeEquals(string expected, string actual)
    {
        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        var actualHash = SHA256.HashData(Encoding.UTF8.GetBytes(actual));
        var result = CryptographicOperations.FixedTimeEquals(expectedHash, actualHash);

        return result;
    }
}
