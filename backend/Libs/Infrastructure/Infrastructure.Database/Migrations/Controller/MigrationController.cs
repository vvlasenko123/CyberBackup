using Infrastructure.Core.Controllers.Internal;
using Infrastructure.Database.Migrations.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Infrastructure.Database.Migrations.Controller;

/// <summary>
/// Контроллер для миграций
/// </summary>
/// <remarks>
/// Доступен только суперадмину, только вне Production (<see cref="InternalController"/>)
/// и только при явно включённой опции <c>PostgresOptions__MigrationEndpointsEnabled=true</c>.
/// Роль совпадает с <c>Security.Auth.Admin.Constants.AuthRoleNames.SuperAdmin</c>.
/// </remarks>
[ApiController]
[Authorize(Roles = SuperAdminRole)]
[TypeFilter(typeof(MigrationEndpointsFilter))]
[Route("migrations")]
public class MigrationController : InternalController
{
    private const string SuperAdminRole = "superadmin";

    private readonly IMigrationRepository _migrationRepository;

    public MigrationController(IMigrationRepository migrationRepository)
    {
        _migrationRepository = migrationRepository;
    }

    /// <summary>
    /// Получение списка примененных миграций
    /// </summary>
    [HttpGet("get-all")]
    public async Task<IActionResult> GetAllMigrations(CancellationToken cancellationToken)
    {
        var result = await _migrationRepository.GetAllMigrations(cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Получение последней примененной миграции
    /// </summary>
    [HttpGet("latest")]
    public async Task<IActionResult> GetLatestMigration(CancellationToken cancellationToken)
    {
        var result = await _migrationRepository.GetLatestAsync(cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Применение всех непримененных миграций
    /// </summary>
    [HttpPost("apply")]
    public async Task<IActionResult> MigrateUpAsync(CancellationToken cancellationToken)
    {
        await _migrationRepository.MigrateUpAsync(cancellationToken);
        return Ok();
    }

    /// <summary>
    /// Откат последней примененной миграции
    /// </summary>
    [HttpPost("rollback")]
    public async Task<IActionResult> MigrateDownAsync(CancellationToken cancellationToken)
    {
        await _migrationRepository.MigrateDownAsync(cancellationToken);
        return Ok();
    }
}