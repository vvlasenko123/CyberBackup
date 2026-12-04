using Microsoft.Extensions.Options;

namespace Application.Abstractions.Services.Mail;

/// <summary>
/// Настройки фонового обработчика очереди писем
/// </summary>
public sealed class EmailOutboxOptions : IValidateOptions<EmailOutboxOptions>
{
    /// <summary>Сколько писем берётся за один проход</summary>
    public int BatchSize { get; init; } = 20;

    /// <summary>Сколько попыток отправки до отметки «не отправлено»</summary>
    public int MaxAttempts { get; init; } = 6;

    /// <summary>Задержка перед второй попыткой; дальше удваивается</summary>
    public int BaseRetryDelaySeconds { get; init; } = 30;

    /// <summary>Верхняя граница задержки между попытками</summary>
    public int MaxRetryDelaySeconds { get; init; } = 1800;

    /// <summary>Аренда письма: если обработчик упал, письмо снова станет доступным через это время</summary>
    public int LeaseSeconds { get; init; } = 120;

    /// <summary>Пауза между проходами, когда очередь пуста</summary>
    public int PollIntervalSeconds { get; init; } = 5;

    /// <summary>Длина ключа шифрования тел писем (AES-256)</summary>
    public const int BodyEncryptionKeyBytes = 32;

    /// <summary>
    /// Ключ AES-256-GCM для тел писем в очереди (Base64, ровно 32 байта): до отправки в теле лежит одноразовая ссылка.
    /// Пусто — тела не шифруются (разработка); смена ключа делает неотправленные письма нечитаемыми — они помечаются
    /// неотправленными, пользователь запрашивает ссылку заново
    /// </summary>
    public string BodyEncryptionKey { get; init; } = string.Empty;

    public ValidateOptionsResult Validate(string? name, EmailOutboxOptions options)
    {
        if (options.BatchSize is < 1 or > 500 || options.MaxAttempts is < 1 or > 50)
            return ValidateOptionsResult.Fail("EmailOutboxOptions: BatchSize 1–500, MaxAttempts 1–50.");
        if (options.BaseRetryDelaySeconds < 1 || options.MaxRetryDelaySeconds < options.BaseRetryDelaySeconds)
            return ValidateOptionsResult.Fail("EmailOutboxOptions: задержки повторов должны быть положительными.");
        if (options.LeaseSeconds is < 10 or > 3600 || options.PollIntervalSeconds is < 1 or > 600)
            return ValidateOptionsResult.Fail("EmailOutboxOptions: LeaseSeconds 10–3600, PollIntervalSeconds 1–600.");
        if (!string.IsNullOrWhiteSpace(options.BodyEncryptionKey) && TryDecodeKey(options.BodyEncryptionKey) is null)
            return ValidateOptionsResult.Fail("EmailOutboxOptions: BodyEncryptionKey должен быть строкой Base64 длиной ровно 32 байта.");
        return ValidateOptionsResult.Success;
    }

    /// <summary>
    /// Ключ из Base64 или <c>null</c>, если он пуст или неверной длины
    /// </summary>
    public static byte[]? TryDecodeKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        try
        {
            var key = Convert.FromBase64String(value.Trim());
            return key.Length == BodyEncryptionKeyBytes ? key : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
