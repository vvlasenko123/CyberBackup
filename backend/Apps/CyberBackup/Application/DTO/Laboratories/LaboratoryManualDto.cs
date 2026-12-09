namespace Application.DTO.Laboratories;

/// <summary>
/// Методичка работы в карточке: имя, тип и размер файла; сам файл — отдельным запросом по правам чтения работы
/// </summary>
public sealed record LaboratoryManualDto
{
    /// <summary>
    /// Идентификатор версии файла: меняется при каждой замене и служит ETag выдачи
    /// </summary>
    public Guid Id { get; init; }
    public string FileName { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public DateTimeOffset UploadedAtUtc { get; init; }
}

/// <summary>
/// Методичка для выдачи файла: метаданные и путь объекта в хранилище
/// </summary>
public sealed record LaboratoryManualFileDto
{
    public Guid Id { get; init; }
    public string StoragePath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
}

/// <summary>
/// Новая методичка, уже записанная в хранилище
/// </summary>
public sealed record LaboratoryManualWrite(
    Guid Id,
    string StoragePath,
    string FileName,
    string ContentType,
    long SizeBytes,
    DateTimeOffset UploadedAtUtc,
    Guid UploadedBy);

/// <summary>
/// Итог замены или удаления методички в БД
/// </summary>
public enum LaboratoryManualChangeStatus
{
    Changed = 0,
    NotFound = 1,
    Archived = 2
}

/// <summary>
/// Итог замены или удаления: <see cref="OrphanStoragePath"/> — прежний объект, на который больше не ссылается ни одна
/// работа (копии на новый период делят объект с оригиналом); его можно удалить из хранилища
/// </summary>
public sealed record LaboratoryManualChangeResult(LaboratoryManualChangeStatus Status, string? OrphanStoragePath);
