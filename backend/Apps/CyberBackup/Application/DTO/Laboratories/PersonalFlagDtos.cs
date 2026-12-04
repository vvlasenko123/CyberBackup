using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Секрет персонального флага работы для настройки стенда (CB-18). Видят только автор работы и администратор
/// </summary>
public sealed record LaboratoryFlagSecretResponse
{
    /// <summary>
    /// Секрет работы: 64 hex-символа
    /// </summary>
    public string Secret { get; init; } = string.Empty;

    /// <summary>
    /// Шаблон флага, например <c>NEO{%s}</c>
    /// </summary>
    public string Template { get; init; } = string.Empty;
}

/// <summary>
/// Попытка сдать персональный флаг другого студента
/// </summary>
public sealed record ForeignFlagAttemptDto
{
    public Guid AttemptId { get; init; }
    public Guid StudentId { get; init; }
    public string StudentFullName { get; init; } = string.Empty;
    public string? StudentGroupName { get; init; }
    public Guid? OwnerId { get; init; }
    public string? OwnerFullName { get; init; }
    public DateTimeOffset AttemptedAtUtc { get; init; }
}

/// <summary>
/// Страница попыток сдать чужой флаг по работе
/// </summary>
public sealed record GetForeignFlagAttemptsRequest
{
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 20;
}

/// <summary>
/// Настройки флага работы, прочитанные с проверкой владения
/// </summary>
/// <param name="HasFlag">У работы включена сдача флага</param>
/// <param name="Mode">Режим флага</param>
/// <param name="Template">Шаблон персонального флага</param>
/// <param name="SecretProtected">Зашифрованный секрет работы</param>
/// <param name="HasExpectedFlag">Задан общий флаг</param>
public sealed record LaboratoryFlagSettings(
    bool HasFlag,
    LaboratoryFlagMode Mode,
    string? Template,
    string? SecretProtected,
    bool HasExpectedFlag);

/// <summary>
/// Что записать в настройки флага при создании или изменении работы
/// </summary>
/// <param name="Mode">Режим флага</param>
/// <param name="Template">Шаблон персонального флага; null — не менять</param>
/// <param name="NewSecretProtected">Зашифрованный секрет; записывается, только если у работы секрета ещё нет</param>
public sealed record LaboratoryFlagWrite(LaboratoryFlagMode Mode, string? Template, string? NewSecretProtected)
{
    /// <summary>
    /// Общий флаг без персональных настроек
    /// </summary>
    public static LaboratoryFlagWrite Static { get; } = new(LaboratoryFlagMode.Static, null, null);
}

/// <summary>
/// Данные для уведомления преподавателя о сдаче чужого флага
/// </summary>
public sealed record ForeignFlagNotificationContext
{
    public Guid? TeacherId { get; init; }
    public string LaboratoryTitle { get; init; } = string.Empty;
    public string StudentFullName { get; init; } = string.Empty;
    public string OwnerFullName { get; init; } = string.Empty;
}
