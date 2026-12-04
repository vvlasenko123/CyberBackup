using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Файл версии отчета
/// </summary>
public sealed record LaboratoryReportFileDto
{
    public string StoragePath { get; init; } = string.Empty;
    public string OriginalFileName { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public long FileSizeBytes { get; init; }
}

