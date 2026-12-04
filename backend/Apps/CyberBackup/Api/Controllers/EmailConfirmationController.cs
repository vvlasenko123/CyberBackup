using Api.Controllers.Models.Request;
using Application.Abstractions.UseCases.Auth.Contracts;
using Infrastructure.Core.Controllers.Public;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

/// <summary>
/// Подтверждение адреса почты (CB-20)
/// </summary>
[ApiController]
[Route("auth/email")]
public sealed class EmailConfirmationController(IEmailConfirmationUseCaseManager confirmation) : PublicController
{
    /// <summary>
    /// Подтвердить адрес по ссылке из письма: 204 или 400 с кодом auth.link_expired, auth.link_used, auth.link_invalid
    /// </summary>
    [AllowAnonymous]
    [HttpPost("confirm")]
    public async Task<IActionResult> Confirm(ConfirmEmailRequest request, CancellationToken cancellationToken)
    {
        await confirmation.ConfirmAsync(request.Token, HttpContext.Connection.RemoteIpAddress?.ToString(), cancellationToken);
        Response.Headers.CacheControl = "no-store";
        return NoContent();
    }

    /// <summary>
    /// Повторно отправить письмо подтверждения на адрес текущего пользователя: 202, 409 — адрес уже подтверждён,
    /// 429 — лимит
    /// </summary>
    [Authorize]
    [HttpPost("confirmation/resend")]
    public async Task<IActionResult> Resend(CancellationToken cancellationToken)
    {
        await confirmation.ResendAsync(cancellationToken);
        return Accepted();
    }
}
