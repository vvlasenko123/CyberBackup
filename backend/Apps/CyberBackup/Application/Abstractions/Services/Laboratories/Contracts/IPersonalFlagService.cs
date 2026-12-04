namespace Application.Abstractions.Services.Laboratories.Contracts;

/// <summary>
/// Ключи персональных флагов (CB-18): ключ стенда студента и защита секрета работы в БД.
/// Сама формула — <see cref="PersonalFlagFormula"/>
/// </summary>
public interface IPersonalFlagService
{
    /// <summary>
    /// Ключи настроены и персональный режим доступен
    /// </summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Ключ стенда студента для работы; детерминированный, в БД не хранится
    /// </summary>
    string StandKey(Guid laboratoryId, Guid studentId);

    /// <summary>
    /// Зашифровать секрет работы для хранения в БД (AES-256-GCM, привязка к id работы)
    /// </summary>
    string ProtectSecret(Guid laboratoryId, string secret);

    /// <summary>
    /// Расшифровать секрет работы из БД
    /// </summary>
    string UnprotectSecret(Guid laboratoryId, string protectedSecret);
}
