using Api.Controllers.Models.Request;
using Application.Abstractions.UseCases.User.Contracts;
using Api.Mappings;
using Infrastructure.Core.Controllers.Public;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

/// <summary>
/// Контроллер пароля пользователя
/// </summary>
[ApiController]
[Route("user/password")]
[Authorize]
public sealed class UserPasswordController : PublicController
{
    private readonly IChangePasswordUseCaseManager _changePasswordUseCaseManager;

    public UserPasswordController(
        IChangePasswordUseCaseManager changePasswordUseCaseManager)
    {
        _changePasswordUseCaseManager = changePasswordUseCaseManager;
    }

    /// <summary>
    /// Сменить пароль текущего пользователя
    /// </summary>
    [HttpPost("change")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken token)
    {
        var dto = request.ToDto();

        await _changePasswordUseCaseManager.Execute(dto, token);

        return NoContent();
    }
}