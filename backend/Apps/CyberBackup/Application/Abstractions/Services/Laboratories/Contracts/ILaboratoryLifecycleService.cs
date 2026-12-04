using Application.DTO.Laboratories;

namespace Application.Abstractions.Services.Laboratories.Contracts;

/// <summary>
/// Перенос работ в новый период и архив вместо удаления (CB-21). Доступно автору работы и администратору
/// </summary>
public interface ILaboratoryLifecycleService
{
    /// <summary>
    /// Скопировать работу в новый период: условие, подсказки, настройки флага и новый срок без сдач и оценок.
    /// Повтор с тем же <paramref name="idempotencyKey"/> возвращает ту же копию
    /// </summary>
    Task<CopyLaboratoryResponse> CopyAsync(
        Guid laboratoryId,
        CopyLaboratoryRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken);

    /// <summary>
    /// Скопировать несколько работ одной операцией: что не получилось — в отчёте по работе, остальное пишется
    /// одной транзакцией
    /// </summary>
    Task<BulkCopyLaboratoriesResponse> BulkCopyAsync(
        BulkCopyLaboratoriesRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken);

    /// <summary>
    /// Отправить работу в архив: студенты её не видят, отчёты и оценки сохраняются
    /// </summary>
    Task<LaboratoryArchiveResponse> ArchiveAsync(Guid laboratoryId, CancellationToken cancellationToken);

    /// <summary>
    /// Вернуть работу из архива
    /// </summary>
    Task<LaboratoryArchiveResponse> UnarchiveAsync(Guid laboratoryId, CancellationToken cancellationToken);

    /// <summary>
    /// Удалить работу; если по ней есть сдачи, попытки, подсказки или прогресс — отправить в архив
    /// </summary>
    Task<DeleteLaboratoryResponse> DeleteAsync(Guid laboratoryId, CancellationToken cancellationToken);
}
