using Application.DTO.Laboratories;

namespace Application.Abstractions.Services.Laboratories.Contracts;

/// <summary>
/// Методички лабораторных работ: права чтения совпадают с правами на саму работу
/// </summary>
public interface ILaboratoryManualRepository
{
    /// <summary>
    /// Методичка работы, которую студент видит (опубликована, не в архиве, назначена его группе); иначе null
    /// </summary>
    Task<LaboratoryManualFileDto?> GetForStudentAsync(Guid studentId, Guid laboratoryId, CancellationToken cancellationToken);

    /// <summary>
    /// Методичка работы автора (администратор — любой работы); иначе null
    /// </summary>
    Task<LaboratoryManualFileDto?> GetForTeacherAsync(Guid laboratoryId, Guid teacherId, bool includeAll, CancellationToken cancellationToken);

    /// <summary>
    /// Можно ли менять методичку: <see cref="LaboratoryManualChangeStatus.Changed"/> — работа автора (или любая для
    /// администратора), не удалена и не в архиве
    /// </summary>
    Task<LaboratoryManualChangeStatus> CheckEditableAsync(Guid laboratoryId, Guid teacherId, bool includeAll, CancellationToken cancellationToken);

    /// <summary>
    /// Заменить методичку работы под блокировкой строки работы; архивную работу не меняет
    /// </summary>
    Task<LaboratoryManualChangeResult> ReplaceAsync(Guid laboratoryId, Guid teacherId, bool includeAll, LaboratoryManualWrite manual,
        CancellationToken cancellationToken);

    /// <summary>
    /// Убрать методичку работы; работа без методички — тоже успех (повтор запроса безопасен)
    /// </summary>
    Task<LaboratoryManualChangeResult> RemoveAsync(Guid laboratoryId, Guid teacherId, bool includeAll, CancellationToken cancellationToken);
}
