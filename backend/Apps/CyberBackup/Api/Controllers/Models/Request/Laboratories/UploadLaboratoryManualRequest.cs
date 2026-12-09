using Microsoft.AspNetCore.Http;

namespace Api.Controllers.Models.Request.Laboratories;

/// <summary>
/// Запрос загрузки методички к лабораторной работе
/// </summary>
public sealed record UploadLaboratoryManualRequest
{
    /// <summary>
    /// Файл методички: PDF или DOCX до 20 МБ
    /// </summary>
    public IFormFile? File { get; init; }
}
