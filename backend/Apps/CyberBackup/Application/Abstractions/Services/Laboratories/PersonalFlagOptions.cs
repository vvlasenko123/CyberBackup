using Microsoft.Extensions.Options;

namespace Application.Abstractions.Services.Laboratories;

/// <summary>
/// Ключи персональных флагов (CB-18). Секция конфигурации <c>PersonalFlagOptions</c>:
/// <c>PersonalFlagOptions__StandKeySecret</c> и <c>PersonalFlagOptions__SecretEncryptionKey</c> — Base64.
/// Если оба ключа пустые, персональный режим выключен: работы со статическим флагом работают как раньше,
/// а создать персональную работу нельзя. Смена любого ключа ломает уже выданные значения, поэтому ключи
/// задаются один раз и хранятся как остальные секреты стенда
/// </summary>
public sealed class PersonalFlagOptions : IValidateOptions<PersonalFlagOptions>
{
    /// <summary>
    /// Минимальная длина ключа стенда в байтах
    /// </summary>
    public const int MinStandKeySecretBytes = 32;

    /// <summary>
    /// Длина ключа шифрования секретов работ (AES-256)
    /// </summary>
    public const int EncryptionKeyBytes = 32;

    /// <summary>
    /// Серверный ключ HMAC для ключа стенда студента: <c>HMAC-SHA256(StandKeySecret, "labId:studentId")</c>.
    /// Base64, не короче 32 байт
    /// </summary>
    public string StandKeySecret { get; init; } = string.Empty;

    /// <summary>
    /// Ключ AES-256-GCM, которым зашифрованы секреты работ в БД, чтобы утечка БД не раскрывала секреты.
    /// Base64, ровно 32 байта
    /// </summary>
    public string SecretEncryptionKey { get; init; } = string.Empty;

    /// <summary>
    /// Персональный режим настроен
    /// </summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(StandKeySecret) && !string.IsNullOrWhiteSpace(SecretEncryptionKey);

    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, PersonalFlagOptions options)
    {
        var hasStandKey = !string.IsNullOrWhiteSpace(options.StandKeySecret);
        var hasEncryptionKey = !string.IsNullOrWhiteSpace(options.SecretEncryptionKey);

        if (!hasStandKey && !hasEncryptionKey)
        {
            return ValidateOptionsResult.Success;
        }

        if (hasStandKey != hasEncryptionKey)
        {
            return ValidateOptionsResult.Fail("Для персональных флагов нужны оба ключа: StandKeySecret и SecretEncryptionKey.");
        }

        var standKey = TryDecode(options.StandKeySecret);

        if (standKey is null || standKey.Length < MinStandKeySecretBytes)
        {
            return ValidateOptionsResult.Fail("StandKeySecret должен быть строкой Base64 длиной не меньше 32 байт.");
        }

        var encryptionKey = TryDecode(options.SecretEncryptionKey);

        if (encryptionKey is null || encryptionKey.Length != EncryptionKeyBytes)
        {
            return ValidateOptionsResult.Fail("SecretEncryptionKey должен быть строкой Base64 длиной ровно 32 байта.");
        }

        return ValidateOptionsResult.Success;
    }

    internal static byte[]? TryDecode(string value)
    {
        try
        {
            return Convert.FromBase64String(value.Trim());
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
