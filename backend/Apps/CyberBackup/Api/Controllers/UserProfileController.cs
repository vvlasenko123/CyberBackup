using Api.Controllers.Models.Request;
using Api.Mappings;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.UserProfiles.Contracts;
using Application.DTO.UserProfiles;
using Infrastructure.Core.Controllers.Public;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

/// <summary>
/// Собственный профиль пользователя: чтение и обновление контактов
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/user/me")]
public sealed class UserProfileController : PublicController
{
    private readonly IJwtService _jwtService;
    private readonly IUserProfileService _profileService;

    public UserProfileController(
        IJwtService jwtService,
        IUserProfileService profileService)
    {
        _jwtService = jwtService;
        _profileService = profileService;
    }

    /// <summary>
    /// Получить свой профиль
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetMe(CancellationToken token)
    {
        var currentUser = _jwtService.GetCurrentUser();
        var user = await _profileService.GetAsync(currentUser.UserId, token);

        return Ok(user.ToResponse());
    }

    /// <summary>
    /// Заменить свои контакты (телефон, Telegram, VK) и текст «О себе». Это полная замена:
    /// не переданное поле очищается
    /// </summary>
    [HttpPut]
    public async Task<IActionResult> UpdateMe(UpdateProfileRequest request, CancellationToken token)
    {
        var currentUser = _jwtService.GetCurrentUser();
        var dto = new UpdateContactsDto
        {
            Phone = request.Phone,
            Telegram = request.Telegram,
            Vk = request.Vk,
            About = request.About
        };

        var user = await _profileService.UpdateContactsAsync(currentUser.UserId, dto, token);

        return Ok(user.ToResponse());
    }
}
