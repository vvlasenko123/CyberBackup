using Api.Controllers.Models.Request.Laboratories;
using Api.Extensions;
using Api.Services.Laboratories;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.DTO.Laboratories;
using Infrastructure.Core.Controllers.Public;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Security.Auth.Admin.Constants;

namespace Api.Controllers;

/// <summary>
/// Контроллер лабораторных работ для студента
/// </summary>
[ApiController]
[Authorize(Roles = AuthRoleNames.Student + "," + AuthRoleNames.Teacher + "," + AuthRoleNames.AdminOrSuperAdmin)]
[Route("api/v1/laboratories")]
public sealed class LaboratoriesController : PublicController
{
    private const long MaxReportUploadRequestBytes = 11 * 1024 * 1024;

    private readonly ILaboratoryService _laboratoryService;
    private readonly ILaboratoryReportUploadRequestFactory _uploadRequestFactory;
    private readonly ILaboratoryReportFileStorage _fileStorage;

    public LaboratoriesController(
        ILaboratoryService laboratoryService,
        ILaboratoryReportUploadRequestFactory uploadRequestFactory,
        ILaboratoryReportFileStorage fileStorage)
    {
        _laboratoryService = laboratoryService;
        _uploadRequestFactory = uploadRequestFactory;
        _fileStorage = fileStorage;
    }

    /// <summary>
    /// Получить список опубликованных лабораторных работ
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetLaboratories(
        [FromQuery] GetLaboratoryListRequest request,
        CancellationToken cancellationToken)
    {
        var response = await _laboratoryService.GetStudentLaboratoriesAsync(request, cancellationToken);
        var result = Ok(response);

        return result;
    }

    /// <summary>
    /// Получить детали лабораторной работы
    /// </summary>
    [HttpGet("{laboratoryId:guid}")]
    public async Task<IActionResult> GetLaboratory(
        Guid laboratoryId,
        CancellationToken cancellationToken)
    {
        var response = await _laboratoryService.GetStudentLaboratoryDetailsAsync(laboratoryId, cancellationToken);
        var result = Ok(response);

        return result;
    }

    /// <summary>
    /// Открыть подсказку
    /// </summary>
    [HttpPost("{laboratoryId:guid}/hints/{hintId:guid}/open")]
    public async Task<IActionResult> OpenHint(
        Guid laboratoryId,
        Guid hintId,
        CancellationToken cancellationToken)
    {
        var response = await _laboratoryService.OpenHintAsync(laboratoryId, hintId, cancellationToken);
        var result = Ok(response);

        return result;
    }

    /// <summary>
    /// Сдать флаг
    /// </summary>
    [HttpPost("{laboratoryId:guid}/flag")]
    public async Task<IActionResult> SubmitFlag(
        Guid laboratoryId,
        SubmitLaboratoryFlagRequest request,
        CancellationToken cancellationToken)
    {
        var response = await _laboratoryService.SubmitFlagAsync(laboratoryId, request, cancellationToken);
        var result = Ok(response);

        return result;
    }

    /// <summary>
    /// Загрузить отчет
    /// </summary>
    [HttpPost("{laboratoryId:guid}/reports")]
    [Consumes("multipart/form-data")]
    // Отчёт до 10 МБ (проверяется в сервисе) + запас на multipart; глобальный лимит Kestrel — 1 МБ
    [RequestSizeLimit(MaxReportUploadRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxReportUploadRequestBytes)]
    public async Task<IActionResult> UploadReport(
        Guid laboratoryId,
        [FromForm] UploadLaboratoryReportRequest request,
        CancellationToken cancellationToken)
    {
        var file = _uploadRequestFactory.Create(request.File);
        var response = await _laboratoryService.UploadReportAsync(laboratoryId, file, cancellationToken);
        var result = Ok(response);

        return result;
    }

    /// <summary>
    /// Получить свой отчет и историю версий
    /// </summary>
    [HttpGet("{laboratoryId:guid}/reports/my")]
    public async Task<IActionResult> GetMyReport(
        Guid laboratoryId,
        CancellationToken cancellationToken)
    {
        var response = await _laboratoryService.GetMyReportAsync(laboratoryId, cancellationToken);
        var result = Ok(response);

        return result;
    }

    /// <summary>
    /// Скачать файл версии своего отчета или открыть его в браузере
    /// </summary>
    [HttpGet("{laboratoryId:guid}/reports/my/versions/{versionId:guid}/file")]
    public async Task<IActionResult> DownloadMyReportFile(
        Guid laboratoryId,
        Guid versionId,
        CancellationToken cancellationToken,
        [FromQuery] bool inline = false)
    {
        var file = await _laboratoryService.GetStudentReportFileAsync(laboratoryId, versionId, cancellationToken);
        var result = this.ProtectedFile(file.ContentType, file.OriginalFileName, file.FileSizeBytes, inline,
            (destination, offset, length, ct) => _fileStorage.CopyToAsync(file.StoragePath, destination, offset, length, ct),
            versionTag: versionId);

        return result;
    }

    /// <summary>
    /// Открыть или скачать методичку работы: те же права, что у карточки работы
    /// </summary>
    [HttpGet("{laboratoryId:guid}/manual")]
    public async Task<IActionResult> DownloadManual(
        Guid laboratoryId,
        [FromServices] ILaboratoryManualService manualService,
        [FromServices] ILaboratoryManualStorage manualStorage,
        CancellationToken cancellationToken,
        [FromQuery] bool inline = false)
    {
        var manual = await manualService.GetForStudentAsync(laboratoryId, cancellationToken);

        return this.ProtectedFile(manual.ContentType, manual.FileName, manual.SizeBytes, inline,
            (destination, offset, length, ct) => manualStorage.CopyToAsync(manual.StoragePath, destination, offset, length, ct),
            versionTag: manual.Id);
    }

    /// <summary>
    /// Получить прогресс текущего студента
    /// </summary>
    [HttpGet("progress/my")]
    public async Task<IActionResult> GetMyProgress(CancellationToken cancellationToken)
    {
        var response = await _laboratoryService.GetMyProgressAsync(cancellationToken);
        var result = Ok(response);

        return result;
    }

    /// <summary>
    /// Получить рейтинг группы текущего студента
    /// </summary>
    [HttpGet("progress/leaderboard")]
    public async Task<IActionResult> GetGroupLeaderboard(CancellationToken cancellationToken)
    {
        var response = await _laboratoryService.GetGroupLeaderboardAsync(cancellationToken);
        var result = Ok(response);

        return result;
    }
}
