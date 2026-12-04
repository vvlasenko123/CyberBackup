using Application.Abstractions.Services.Laboratories.Contracts;
using Application.DTO.Laboratories;
using Infrastructure.Core.Controllers.Public;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Security.Auth.Admin.Constants;

namespace Api.Controllers;

/// <summary>
/// Перенос лабораторных работ в новый период, архив и удаление (CB-21): автор работы или администратор,
/// чужая работа — 404
/// </summary>
[ApiController]
[Authorize(Roles = AuthRoleNames.Teacher + "," + AuthRoleNames.AdminOrSuperAdmin)]
[Route("api/v1/teacher/laboratories")]
public sealed class TeacherLaboratoryLifecycleController : PublicController
{
    private const string IdempotencyKeyHeader = "Idempotency-Key";

    private readonly ILaboratoryLifecycleService _lifecycleService;

    /// <summary>
    /// Контроллер переноса и архива работ
    /// </summary>
    public TeacherLaboratoryLifecycleController(ILaboratoryLifecycleService lifecycleService)
    {
        _lifecycleService = lifecycleService;
    }

    /// <summary>
    /// Скопировать работу в новый период (CB-21): условие, подсказки, настройки флага и новый срок,
    /// без сдач, попыток и оценок. Повтор с тем же <c>Idempotency-Key</c> возвращает ту же копию
    /// </summary>
    [HttpPost("{laboratoryId:guid}/copy")]
    public async Task<IActionResult> CopyLaboratory(
        Guid laboratoryId,
        CopyLaboratoryRequest request,
        [FromHeader(Name = IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var response = await _lifecycleService.CopyAsync(laboratoryId, request, idempotencyKey, cancellationToken);
        var result = Ok(response);

        return result;
    }

    /// <summary>
    /// Скопировать несколько работ (список или блок) одной операцией с отчётом «скопировано N, ошибок M»
    /// </summary>
    [HttpPost("copy")]
    public async Task<IActionResult> BulkCopyLaboratories(
        BulkCopyLaboratoriesRequest request,
        [FromHeader(Name = IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var response = await _lifecycleService.BulkCopyAsync(request, idempotencyKey, cancellationToken);
        var result = Ok(response);

        return result;
    }

    /// <summary>
    /// Отправить работу в архив: студенты её не видят, отчёты, оценки и ведомость сохраняются
    /// </summary>
    [HttpPost("{laboratoryId:guid}/archive")]
    public async Task<IActionResult> ArchiveLaboratory(
        Guid laboratoryId,
        CancellationToken cancellationToken)
    {
        var response = await _lifecycleService.ArchiveAsync(laboratoryId, cancellationToken);
        var result = Ok(response);

        return result;
    }

    /// <summary>
    /// Вернуть работу из архива
    /// </summary>
    [HttpPost("{laboratoryId:guid}/unarchive")]
    public async Task<IActionResult> UnarchiveLaboratory(
        Guid laboratoryId,
        CancellationToken cancellationToken)
    {
        var response = await _lifecycleService.UnarchiveAsync(laboratoryId, cancellationToken);
        var result = Ok(response);

        return result;
    }

    /// <summary>
    /// Удалить лабораторную работу. Если по ней есть сдачи, попытки, подсказки или прогресс — она уходит в архив,
    /// а отчёты и оценки сохраняются (<c>result: "archived"</c>)
    /// </summary>
    [HttpDelete("{laboratoryId:guid}")]
    public async Task<IActionResult> DeleteLaboratory(
        Guid laboratoryId,
        CancellationToken cancellationToken)
    {
        var response = await _lifecycleService.DeleteAsync(laboratoryId, cancellationToken);
        var result = Ok(response);

        return result;
    }
}
