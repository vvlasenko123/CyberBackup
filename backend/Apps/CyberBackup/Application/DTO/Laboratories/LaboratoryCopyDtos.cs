using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Что делать с секретом персонального флага при копировании (CB-21)
/// </summary>
public enum LaboratoryCopyFlagSecret
{
    /// <summary>
    /// Новый секрет: флаги прошлого периода не подходят (по умолчанию)
    /// </summary>
    Regenerate = 0,

    /// <summary>
    /// Тот же секрет: стенд не нужно перенастраивать
    /// </summary>
    Keep = 1
}

/// <summary>
/// Общие настройки переноса работ в новый период
/// </summary>
public abstract record LaboratoryCopySettings
{
    /// <summary>
    /// Группы нового периода; пусто — работа видна всем группам автора, как при создании
    /// </summary>
    public IReadOnlyCollection<Guid>? GroupIds { get; init; }

    /// <summary>
    /// Новый срок сдачи; нельзя вместе с <see cref="ShiftDays"/>
    /// </summary>
    public DateTimeOffset? DeadlineAtUtc { get; init; }

    /// <summary>
    /// Сдвиг срока источника на N дней; у работы без срока срока не будет
    /// </summary>
    public int? ShiftDays { get; init; }

    /// <summary>
    /// Подпись периода, например «2027/28»: название станет «Название (2027/28)»; пусто — «Название (копия)»
    /// </summary>
    public string? PeriodLabel { get; init; }

    /// <summary>
    /// Опубликовать копии сразу; иначе — черновики
    /// </summary>
    public bool Publish { get; init; }

    /// <summary>
    /// Секрет персонального флага: новый (по умолчанию) или тот же
    /// </summary>
    public LaboratoryCopyFlagSecret FlagSecret { get; init; } = LaboratoryCopyFlagSecret.Regenerate;
}

/// <summary>
/// Копирование одной работы
/// </summary>
public sealed record CopyLaboratoryRequest : LaboratoryCopySettings
{
    /// <summary>
    /// Название копии; пусто — по подписи периода или «(копия)»
    /// </summary>
    public string? Title { get; init; }
}

/// <summary>
/// Массовое копирование: либо список работ, либо все работы блока
/// </summary>
public sealed record BulkCopyLaboratoriesRequest : LaboratoryCopySettings
{
    public IReadOnlyCollection<Guid>? LaboratoryIds { get; init; }

    public string? Block { get; init; }
}

/// <summary>
/// Результат копирования одной работы в массовой операции
/// </summary>
public sealed record LaboratoryCopyItemDto
{
    public Guid SourceLaboratoryId { get; init; }

    public string? SourceTitle { get; init; }

    public bool IsCopied { get; init; }

    public Guid? LaboratoryId { get; init; }

    public string? Title { get; init; }

    public DateTimeOffset? DeadlineAtUtc { get; init; }

    public string? ErrorCode { get; init; }

    public string? ErrorMessage { get; init; }
}

/// <summary>
/// Итог массового копирования: «скопировано N, ошибок M»
/// </summary>
public sealed record BulkCopyLaboratoriesResponse
{
    public int Copied { get; init; }

    public int Failed { get; init; }

    public bool IsPublished { get; init; }

    public IReadOnlyCollection<LaboratoryCopyItemDto> Items { get; init; } = [];
}

/// <summary>
/// Созданная копия
/// </summary>
public sealed record CopyLaboratoryResponse
{
    public Guid Id { get; init; }

    public Guid SourceLaboratoryId { get; init; }

    public string Title { get; init; } = string.Empty;

    public bool IsPublished { get; init; }

    public DateTimeOffset? DeadlineAtUtc { get; init; }
}

/// <summary>
/// Итог удаления: без связанных данных работа удаляется, с ними — уходит в архив
/// </summary>
public sealed record DeleteLaboratoryResponse
{
    public const string Deleted = "deleted";
    public const string Archived = "archived";

    public string Result { get; init; } = Deleted;

    public DateTimeOffset? ArchivedAtUtc { get; init; }
}

/// <summary>
/// Состояние архива работы
/// </summary>
public sealed record LaboratoryArchiveResponse
{
    public Guid Id { get; init; }

    public bool IsArchived { get; init; }

    public DateTimeOffset? ArchivedAtUtc { get; init; }
}

/// <summary>
/// Источник копирования: то, что нужно сервису до записи (владение, флаг, срок)
/// </summary>
public sealed record LaboratoryCopySource
{
    public Guid Id { get; init; }

    public string Title { get; init; } = string.Empty;

    public bool HasFlag { get; init; }

    public LaboratoryFlagMode FlagMode { get; init; }

    public string? FlagSecretProtected { get; init; }

    public DateTimeOffset? DeadlineAtUtc { get; init; }
}

/// <summary>
/// Одна копия к записи: всё остальное копируется из источника в SQL
/// </summary>
public sealed record LaboratoryCopyPlanItem(
    Guid SourceId,
    Guid NewId,
    string Title,
    DateTimeOffset? DeadlineAtUtc,
    string? FlagSecretProtected);

/// <summary>
/// Операция копирования целиком: пишется одной транзакцией вместе с записью идемпотентности
/// </summary>
public sealed record LaboratoryCopyPlan
{
    public Guid UserId { get; init; }

    /// <summary>
    /// Автор копии, если у источника автора нет (удалён)
    /// </summary>
    public Guid FallbackAuthorId { get; init; }

    public IReadOnlyCollection<LaboratoryCopyPlanItem> Items { get; init; } = [];

    public IReadOnlyCollection<Guid> GroupIds { get; init; } = [];

    public bool Publish { get; init; }

    public DateTimeOffset NowUtc { get; init; }

    public string? IdempotencyKey { get; init; }

    public string RequestHash { get; init; } = string.Empty;

    /// <summary>
    /// Ответ, который вернётся и при повторе с тем же ключом
    /// </summary>
    public string ResponseJson { get; init; } = string.Empty;

    /// <summary>
    /// Текст уведомления студентам об опубликованных копиях; null — без уведомлений
    /// </summary>
    public LaboratoryCopyNotification? Notification { get; init; }
}

/// <summary>
/// Уведомление студентам групп новых копий
/// </summary>
public sealed record LaboratoryCopyNotification(string Title, string Message);

/// <summary>
/// Сохранённый результат операции с тем же ключом идемпотентности
/// </summary>
public sealed record LaboratoryCopyReplay(string RequestHash, string ResponseJson);

/// <summary>
/// Итог записи операции: либо записана, либо уже была с этим ключом (тогда <see cref="Replay"/>)
/// </summary>
public sealed record LaboratoryCopyCommitResult
{
    public LaboratoryCopyReplay? Replay { get; init; }

    /// <summary>
    /// Созданные уведомления: кому отправить push после фиксации
    /// </summary>
    public IReadOnlyCollection<LaboratoryCopyNotificationRecipient> Recipients { get; init; } = [];
}

/// <summary>
/// Созданное уведомление студента
/// </summary>
public sealed record LaboratoryCopyNotificationRecipient
{
    public Guid NotificationId { get; init; }

    public Guid UserId { get; init; }
}

/// <summary>
/// Итог удаления в хранилище
/// </summary>
public enum LaboratoryRemoveOutcome
{
    NotFound = 0,
    Deleted = 1,
    Archived = 2
}

/// <summary>
/// Итог удаления и время архивирования
/// </summary>
public sealed record LaboratoryRemoveResult(LaboratoryRemoveOutcome Outcome, DateTimeOffset? ArchivedAtUtc);
