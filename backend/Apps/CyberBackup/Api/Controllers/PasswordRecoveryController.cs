using Api.Controllers.Models.Request;
using Application.Abstractions.UseCases.Auth.PasswordRecovery;
using Application.Abstractions.UseCases.Auth.Contracts;
using Domain.Auth;
using Infrastructure.Core.Controllers.Public;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

/// <summary>
/// Восстановление пароля по ссылке из письма (CB-20)
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("auth/password")]
public sealed class PasswordRecoveryController(IPasswordRecoveryUseCaseManager recovery) : PublicController
{
    /// <summary>Публичный ответ одинаков для любого адреса, чтобы по нему нельзя было перебрать учётные записи.</summary>
    internal const string ForgotAcceptedMessage =
        "Если к адресу привязан аккаунт NeoLab, на него придёт письмо со ссылкой для смены пароля";

    /// <summary>
    /// Запросить письмо со ссылкой для смены пароля. Ответ 202 одинаков для любого адреса; 429 — лимит запросов
    /// </summary>
    [HttpPost("forgot")]
    public async Task<IActionResult> Forgot(ForgotPasswordRequest request, CancellationToken cancellationToken)
    {
        await recovery.RequestAsync(request.Email, ClientIp, cancellationToken);
        Response.Headers.CacheControl = "no-store";
        return Accepted(new { message = ForgotAcceptedMessage });
    }

    /// <summary>
    /// Проверить ссылку перед показом формы нового пароля: 200 со сроком действия или 400 с кодом
    /// auth.link_expired, auth.link_used, auth.link_invalid
    /// </summary>
    [HttpGet("reset/validate")]
    public async Task<IActionResult> Validate([FromQuery] string? token, CancellationToken cancellationToken)
    {
        var lookup = await recovery.ValidateAsync(token, ClientIp, cancellationToken);
        Response.Headers.CacheControl = "no-store";

        if (lookup.Status != UserTokenStatus.Valid)
        {
            throw AccountLinkErrors.For(lookup.Status);
        }

        return Ok(new { status = "valid", expiresAt = lookup.ExpiresAtUtc });
    }

    /// <summary>
    /// Задать новый пароль по ссылке. Ссылка гасится, все сессии пользователя завершаются
    /// </summary>
    [HttpPost("reset")]
    public async Task<IActionResult> Reset(ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        await recovery.ResetAsync(request.Token, request.NewPassword, ClientIp, cancellationToken);
        Response.Headers.CacheControl = "no-store";
        return NoContent();
    }

    private string? ClientIp => HttpContext.Connection.RemoteIpAddress?.ToString();

}
