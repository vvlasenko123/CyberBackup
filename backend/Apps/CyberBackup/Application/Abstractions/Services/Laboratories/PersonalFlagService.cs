using System.Security.Cryptography;
using System.Text;
using Application.Abstractions.Services.Laboratories.Contracts;
using Infrastructure.Exceptions;
using Microsoft.Extensions.Options;

namespace Application.Abstractions.Services.Laboratories;

/// <inheritdoc />
public sealed class PersonalFlagService : IPersonalFlagService
{
    private const string FormatPrefix = "v1:";
    private const int NonceBytes = 12;
    private const int TagBytes = 16;

    private readonly byte[]? _standKeySecret;
    private readonly byte[]? _encryptionKey;

    public PersonalFlagService(IOptions<PersonalFlagOptions> options)
    {
        var value = options.Value;

        if (value.IsConfigured)
        {
            _standKeySecret = PersonalFlagOptions.TryDecode(value.StandKeySecret);
            _encryptionKey = PersonalFlagOptions.TryDecode(value.SecretEncryptionKey);
        }
    }

    /// <inheritdoc />
    public bool IsAvailable => _standKeySecret is { Length: >= PersonalFlagOptions.MinStandKeySecretBytes }
                               && _encryptionKey is { Length: PersonalFlagOptions.EncryptionKeyBytes };

    /// <inheritdoc />
    public string StandKey(Guid laboratoryId, Guid studentId)
    {
        EnsureAvailable();
        var result = PersonalFlagFormula.StandKey(_standKeySecret!, laboratoryId, studentId);

        return result;
    }

    /// <inheritdoc />
    public string ProtectSecret(Guid laboratoryId, string secret)
    {
        EnsureAvailable();
        var plaintext = Encoding.UTF8.GetBytes(secret);
        var buffer = new byte[NonceBytes + TagBytes + plaintext.Length];
        var nonce = buffer.AsSpan(0, NonceBytes);
        var tag = buffer.AsSpan(NonceBytes, TagBytes);
        var ciphertext = buffer.AsSpan(NonceBytes + TagBytes);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(_encryptionKey!, TagBytes);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, AssociatedData(laboratoryId));

        var result = FormatPrefix + Convert.ToBase64String(buffer);

        return result;
    }

    /// <inheritdoc />
    public string UnprotectSecret(Guid laboratoryId, string protectedSecret)
    {
        EnsureAvailable();

        try
        {
            if (!protectedSecret.StartsWith(FormatPrefix, StringComparison.Ordinal))
            {
                throw new CryptographicException("Unknown secret format");
            }

            var buffer = Convert.FromBase64String(protectedSecret[FormatPrefix.Length..]);

            if (buffer.Length <= NonceBytes + TagBytes)
            {
                throw new CryptographicException("Secret is too short");
            }

            var plaintext = new byte[buffer.Length - NonceBytes - TagBytes];
            using var aes = new AesGcm(_encryptionKey!, TagBytes);
            aes.Decrypt(
                buffer.AsSpan(0, NonceBytes),
                buffer.AsSpan(NonceBytes + TagBytes),
                buffer.AsSpan(NonceBytes, TagBytes),
                plaintext,
                AssociatedData(laboratoryId));

            var result = Encoding.UTF8.GetString(plaintext);

            return result;
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            // Ключ сменили или запись повреждена: деталей наружу не отдаём
            throw new LaboratoryException(
                ErrorCodes.LaboratoryPersonalFlagsUnavailable,
                "Персональные флаги этой работы сейчас недоступны. Обратитесь к администратору.");
        }
    }

    private static byte[] AssociatedData(Guid laboratoryId)
    {
        var result = Encoding.UTF8.GetBytes($"laboratory_flag_secret:{laboratoryId:D}");

        return result;
    }

    private void EnsureAvailable()
    {
        if (!IsAvailable)
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryPersonalFlagsUnavailable,
                "Персональные флаги не настроены на сервере. Обратитесь к администратору.");
        }
    }
}
