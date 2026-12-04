using System.Security.Cryptography;

namespace Application.Abstractions.Services.User;

/// <summary>
/// Генератор временных паролей для учётных записей, созданных администратором
/// </summary>
public static class TemporaryPasswordGenerator
{
    /// <summary>
    /// Длина временного пароля (≈ 70 бит энтропии)
    /// </summary>
    public const int Length = 12;

    // Без похожих символов (0/O, 1/l/I), чтобы пароль было легко переписать с листа
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";

    /// <summary>
    /// Криптографически случайный пароль
    /// </summary>
    public static string Generate() => RandomNumberGenerator.GetString(Alphabet, Length);
}
