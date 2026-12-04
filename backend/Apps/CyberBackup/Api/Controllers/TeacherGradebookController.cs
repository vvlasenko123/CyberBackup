using Application.Abstractions.Services.Laboratories.Contracts;
using Application.Abstractions.Services.Laboratories.GradebookExport;
using Application.DTO.Laboratories;
using Infrastructure.Core.Controllers.Public;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Security.Auth.Admin.Constants;

namespace Api.Controllers;

/// <summary>
/// Контроллер ведомости преподавателя
/// </summary>
[ApiController]
[Authorize(Roles = AuthRoleNames.Teacher + "," + AuthRoleNames.AdminOrSuperAdmin)]
[Route("api/v1/teacher/gradebook")]
public sealed class TeacherGradebookController : PublicController
{
    private readonly ILaboratoryService _laboratoryService;
    private readonly IGradebookExportService _exportService;

    public TeacherGradebookController(ILaboratoryService laboratoryService, IGradebookExportService exportService)
    {
        _laboratoryService = laboratoryService;
        _exportService = exportService;
    }

    /// <summary>
    /// Получить ведомость студентов
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetGradebook(
        [FromQuery] GetTeacherGradebookRequest request,
        CancellationToken cancellationToken)
    {
        var response = await _laboratoryService.GetTeacherGradebookAsync(request, cancellationToken);
        var result = Ok(response);

        return result;
    }

    /// <summary>
    /// Матрица ведомости «студент × работа» со статусами и баллами
    /// </summary>
    [HttpGet("matrix")]
    public async Task<IActionResult> GetMatrix(
        [FromQuery] GetTeacherGradebookMatrixRequest request,
        CancellationToken cancellationToken)
    {
        var response = await _laboratoryService.GetTeacherGradebookMatrixAsync(request, cancellationToken);
        var result = Ok(response);

        return result;
    }

    /// <summary>
    /// Обновить запись ведомости
    /// </summary>
    [HttpPut("{studentId:guid}")]
    public async Task<IActionResult> UpdateGradebook(
        Guid studentId,
        UpdateTeacherGradebookRequest request,
        CancellationToken cancellationToken)
    {
        var response = await _laboratoryService.UpdateGradebookAsync(studentId, request, cancellationToken);
        var result = Ok(response);

        return result;
    }

    /// <summary>
    /// Экспортировать ведомость в Excel. Одновременных выгрузок не больше
    /// <c>GradebookExportOptions__MaxConcurrentExports</c> на экземпляр (лишние — 429 с Retry-After),
    /// строк не больше <c>GradebookExportOptions__MaxRows</c>
    /// </summary>
    [HttpGet("export")]
    public async Task<IActionResult> ExportGradebook(CancellationToken cancellationToken)
    {
        // Книга пишется потоково в сжатом виде: в памяти только готовый файл, без модели всех ячеек
        var content = new MemoryStream();
        try
        {
            await _exportService.ExportAsync(content, cancellationToken);
        }
        catch
        {
            await content.DisposeAsync();
            throw;
        }

        content.Position = 0;
        var fileName = $"Ведомость_{DateTime.UtcNow:yyyy-MM-dd}.xlsx";
        return File(content,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            fileName);
    }
}
