using Application.DTO.Laboratories;

namespace Application.Abstractions.Services.Laboratories.Contracts;

/// <summary>
/// Методичка к лабораторной работе: преподаватель прикладывает файл, студент назначенной группы открывает его из карточки
/// </summary>
public interface ILaboratoryManualService
{
    /// <summary>
    /// Методичка работы для текущего студента
    /// </summary>
    Task<LaboratoryManualFileDto> GetForStudentAsync(Guid laboratoryId, CancellationToken cancellationToken);

    /// <summary>
    /// Методичка работы для автора или администратора
    /// </summary>
    Task<LaboratoryManualFileDto> GetForTeacherAsync(Guid laboratoryId, CancellationToken cancellationToken);

    /// <summary>
    /// Приложить или заменить методичку (PDF или DOCX до 20 МБ, тип по содержимому)
    /// </summary>
    Task<LaboratoryManualDto> ReplaceAsync(Guid laboratoryId, UploadLaboratoryReportFileDto file, CancellationToken cancellationToken);

    /// <summary>
    /// Убрать методичку из работы
    /// </summary>
    Task RemoveAsync(Guid laboratoryId, CancellationToken cancellationToken);
}
