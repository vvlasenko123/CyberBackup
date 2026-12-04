using Application.DTO.Laboratories;

namespace Application.Abstractions.Services.Laboratories.Contracts;

/// <summary>
/// Перенос работ в новый период и архив (CB-21)
/// </summary>
public interface ILaboratoryLifecycleRepository
{
    /// <summary>
    /// Неудалённые работы автора (любые для администратора) по списку или по блоку — один запрос.
    /// Архивные тоже подходят: их и переносят в новый период
    /// </summary>
    Task<IReadOnlyCollection<LaboratoryCopySource>> GetCopySourcesAsync(
        IReadOnlyCollection<Guid>? laboratoryIds,
        string? block,
        int limit,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken);

    /// <summary>
    /// Записанная операция копирования пользователя с этим ключом, если она моложе <paramref name="notBeforeUtc"/>
    /// </summary>
    Task<LaboratoryCopyReplay?> FindCopyOperationAsync(
        Guid userId,
        string idempotencyKey,
        DateTimeOffset notBeforeUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Одной транзакцией: занять ключ идемпотентности (параллельный повтор ждёт и получает записанный ответ),
    /// вставить копии пакетами (работы, подсказки, группы) и уведомления студентам опубликованных копий
    /// </summary>
    Task<LaboratoryCopyCommitResult> CommitCopyAsync(
        LaboratoryCopyPlan plan,
        DateTimeOffset idempotencyNotBeforeUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Отправить работу в архив; null — работы нет или она чужая. Повтор возвращает прежнюю дату
    /// </summary>
    Task<DateTimeOffset?> ArchiveAsync(
        Guid laboratoryId,
        Guid teacherId,
        bool includeAll,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Вернуть работу из архива; false — работы нет или она чужая
    /// </summary>
    Task<bool> UnarchiveAsync(
        Guid laboratoryId,
        Guid teacherId,
        bool includeAll,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Удалить работу без сдач, попыток, открытых подсказок и прогресса; с ними — отправить в архив. Один запрос
    /// под блокировкой строки работы
    /// </summary>
    Task<LaboratoryRemoveResult> DeleteOrArchiveAsync(
        Guid laboratoryId,
        Guid teacherId,
        bool includeAll,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);
}
