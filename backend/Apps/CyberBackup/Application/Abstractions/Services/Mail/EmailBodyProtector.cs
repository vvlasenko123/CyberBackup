using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Application.Abstractions.Services.Mail;

/// <summary>
/// Шифрование тел писем в <c>email_outbox</c> (AES-256-GCM, как секреты персональных флагов CB-18).
/// В теле письма до отправки лежит одноразовая ссылка с токеном, а в <c>user_action_tokens</c> — только его хэш:
/// без шифрования копия или дамп БД за окно жизни ссылки давали бы готовую ссылку сброса пароля.
/// Собирать письмо при отправке не помогает: токен всё равно пришлось бы хранить до отправки.
/// Связанные данные — идентификатор письма, поэтому шифротекст нельзя переставить в другую строку.
/// Без ключа (<c>EmailOutboxOptions__BodyEncryptionKey</c> пуст) тело хранится как раньше; в Production
/// с включённой почтой такой запуск останавливается проверкой конфигурации
/// </summary>
public sealed class EmailBodyProtector
{
    /// <summary>
    /// Признак зашифрованного тела; строки без него — письма, поставленные до включения шифрования
    /// </summary>
    public const string FormatPrefix = "enc:v1:";

    private const int NonceBytes = 12;
    private const int TagBytes = 16;

    private readonly byte[]? _key;

    public EmailBodyProtector(IOptions<EmailOutboxOptions> options)
    {
        _key = EmailOutboxOptions.TryDecodeKey(options.Value.BodyEncryptionKey);
    }

    /// <summary>
    /// Ключ задан: новые письма шифруются
    /// </summary>
    public bool IsEnabled => _key is not null;

    /// <summary>
    /// Зашифровать тело письма <paramref name="mailId"/>; без ключа вернуть как есть
    /// </summary>
    public string Protect(Guid mailId, string body)
    {
        if (_key is null || body.Length == 0)
        {
            return body;
        }

        var plaintext = Encoding.UTF8.GetBytes(body);
        var buffer = new byte[NonceBytes + TagBytes + plaintext.Length];
        var nonce = buffer.AsSpan(0, NonceBytes);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(_key, TagBytes);
        aes.Encrypt(nonce, plaintext, buffer.AsSpan(NonceBytes + TagBytes), buffer.AsSpan(NonceBytes, TagBytes),
            AssociatedData(mailId));

        return FormatPrefix + Convert.ToBase64String(buffer);
    }

    /// <summary>
    /// Расшифровать тело. Тело без признака шифрования возвращается как есть
    /// </summary>
    /// <returns><c>false</c>, если ключа нет, он сменился или запись повреждена</returns>
    public bool TryUnprotect(Guid mailId, string stored, out string body)
    {
        body = stored;
        if (!stored.StartsWith(FormatPrefix, StringComparison.Ordinal))
        {
            return true;
        }

        body = string.Empty;
        if (_key is null)
        {
            return false;
        }

        try
        {
            var buffer = Convert.FromBase64String(stored[FormatPrefix.Length..]);
            if (buffer.Length < NonceBytes + TagBytes)
            {
                return false;
            }

            var plaintext = new byte[buffer.Length - NonceBytes - TagBytes];
            using var aes = new AesGcm(_key, TagBytes);
            aes.Decrypt(buffer.AsSpan(0, NonceBytes), buffer.AsSpan(NonceBytes + TagBytes),
                buffer.AsSpan(NonceBytes, TagBytes), plaintext, AssociatedData(mailId));
            body = Encoding.UTF8.GetString(plaintext);
            return true;
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            return false;
        }
    }

    private static byte[] AssociatedData(Guid mailId) => Encoding.UTF8.GetBytes("email_outbox:" + mailId.ToString("N"));
}
