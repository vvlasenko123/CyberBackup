using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Сохраненный файл отчета
/// </summary>
public sealed record SavedLaboratoryReportFileDto(
    string StoragePath,
    string OriginalFileName,
    string ContentType,
    long FileSizeBytes);

