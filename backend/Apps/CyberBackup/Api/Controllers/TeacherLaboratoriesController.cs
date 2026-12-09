using Api.Controllers.Models.Request.Laboratories;
using Api.Extensions;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.DTO.Laboratories;
using Infrastructure.Core.Controllers.Public;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Security.Auth.Admin.Constants;

namespace Api.Controllers;

/// <summary>
/// Контроллер управления лабораторными работами преподавателем
/// </summary>
[ApiController]
[Authorize(Roles = AuthRoleNames.Teacher + "," + AuthRoleNames.AdminOrSuperAdmin)]
[Route("api/v1/teacher/laboratories")]
public sealed class TeacherLaboratoriesController : PublicController
{
    // Методичка до 20 МБ (проверяется в сервисе) + запас на multipart; глобальный лимит Kestrel — 1 МБ
    private const long MaxManualUploadRequestBytes = 21 * 1024 * 1024;

    private readonly ILaboratoryService _laboratoryService;

    public TeacherLaboratoriesController(ILaboratoryService laboratoryService)
    {
        _laboratoryService = laboratoryService;
    }

    /// <summary>
    /// Получить список лабораторных работ
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetLaboratories(
        [FromQuery] GetTeacherLaboratoryListRequest request,
        CancellationToken cancellationToken)
    {
        var response = await _laboratoryService.GetTeacherLaboratoriesAsync(request, cancellationToken);
        var result = Ok(response);

        return result;
    }

    /// <summary>
    /// Получить лабораторную работу
    /// </summary>
    [HttpGet("{laboratoryId:guid}")]
    public async Task<IActionResult> GetLaboratory(
        Guid laboratoryId,
        CancellationToken cancellationToken)
    {
        var response = await _laboratoryService.GetTeacherLaboratoryDetailsAsync(laboratoryId, cancellationToken);
        var result = Ok(response);

        return result;
    }

    /// <summary>
    /// Создать лабораторную работу
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> CreateLaboratory(
        CreateLaboratoryRequest request,
        CancellationToken cancellationToken)
    {
        var response = await _laboratoryService.CreateLaboratoryAsync(request, cancellationToken);
        var result = Ok(response);

        return result;
    }

    /// <summary>
    /// Обновить лабораторную работу
    /// </summary>
    [HttpPut("{laboratoryId:guid}")]
    public async Task<IActionResult> UpdateLaboratory(
        Guid laboratoryId,
        UpdateLaboratoryRequest request,
        CancellationToken cancellationToken)
    {
        await _laboratoryService.UpdateLaboratoryAsync(laboratoryId, request, cancellationToken);
        var result = Ok();

        return result;
    }

    /// <summary>
    /// Приложить или заменить методичку к заданию (PDF или DOCX до 20 МБ)
    /// </summary>
    [HttpPut("{laboratoryId:guid}/manual")]
    // Без [Consumes]: иначе запрос без прав получал бы 415 раньше 401/403
    [RequestSizeLimit(MaxManualUploadRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxManualUploadRequestBytes)]
    public async Task<IActionResult> UploadManual(
        Guid laboratoryId,
        [FromForm] UploadLaboratoryManualRequest request,
        [FromServices] ILaboratoryManualService manualService,
        CancellationToken cancellationToken)
    {
        var file = request.File is null
            ? new UploadLaboratoryReportFileDto(Stream.Null, string.Empty, string.Empty, 0)
            : new UploadLaboratoryReportFileDto(request.File.OpenReadStream(), request.File.FileName, request.File.ContentType,
                request.File.Length);
        var response = await manualService.ReplaceAsync(laboratoryId, file, cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Убрать методичку из работы
    /// </summary>
    [HttpDelete("{laboratoryId:guid}/manual")]
    public async Task<IActionResult> DeleteManual(
        Guid laboratoryId,
        [FromServices] ILaboratoryManualService manualService,
        CancellationToken cancellationToken)
    {
        await manualService.RemoveAsync(laboratoryId, cancellationToken);

        return NoContent();
    }

    /// <summary>
    /// Открыть или скачать методичку работы (автор или администратор)
    /// </summary>
    [HttpGet("{laboratoryId:guid}/manual")]
    public async Task<IActionResult> DownloadManual(
        Guid laboratoryId,
        [FromServices] ILaboratoryManualService manualService,
        [FromServices] ILaboratoryManualStorage manualStorage,
        CancellationToken cancellationToken,
        [FromQuery] bool inline = false)
    {
        var manual = await manualService.GetForTeacherAsync(laboratoryId, cancellationToken);

        return this.ProtectedFile(manual.ContentType, manual.FileName, manual.SizeBytes, inline,
            (destination, offset, length, ct) => manualStorage.CopyToAsync(manual.StoragePath, destination, offset, length, ct),
            versionTag: manual.Id);
    }

    /// <summary>
    /// Секрет персонального флага для настройки стенда (только автор работы и администратор)
    /// </summary>
    [HttpGet("{laboratoryId:guid}/flag-secret")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetFlagSecret(
        Guid laboratoryId,
        CancellationToken cancellationToken)
    {
        var response = await _laboratoryService.GetFlagSecretAsync(laboratoryId, cancellationToken);
        var result = Ok(response);

        return result;
    }

    /// <summary>
    /// Перевыпустить секрет персонального флага: у всех студентов изменятся флаги
    /// </summary>
    [HttpPost("{laboratoryId:guid}/flag-secret/regenerate")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> RegenerateFlagSecret(
        Guid laboratoryId,
        CancellationToken cancellationToken)
    {
        var response = await _laboratoryService.RegenerateFlagSecretAsync(laboratoryId, cancellationToken);
        var result = Ok(response);

        return result;
    }

    /// <summary>
    /// Попытки сдать чужой персональный флаг по работе, новые сверху
    /// </summary>
    [HttpGet("{laboratoryId:guid}/foreign-flag-attempts")]
    public async Task<IActionResult> GetForeignFlagAttempts(
        Guid laboratoryId,
        [FromQuery] GetForeignFlagAttemptsRequest request,
        CancellationToken cancellationToken)
    {
        var response = await _laboratoryService.GetForeignFlagAttemptsAsync(laboratoryId, request, cancellationToken);
        var result = Ok(response);

        return result;
    }

    /// <summary>
    /// Получить список уникальных блоков
    /// </summary>
    [HttpGet("blocks")]
    public async Task<IActionResult> GetBlocks(CancellationToken cancellationToken)
    {
        var blocks = await _laboratoryService.GetDistinctBlocksAsync(cancellationToken);
        return Ok(blocks);
    }
}
