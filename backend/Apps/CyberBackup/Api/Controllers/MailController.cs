using System.ComponentModel.DataAnnotations;
using Application.Abstractions.Services.Mail;
using Infrastructure.Core.Controllers.Public;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Security.Auth.Admin.Constants;

namespace Api.Controllers;

/// <summary>Проверка почтовой интеграции администратором стенда.</summary>
[ApiController]
[Authorize(Roles = AuthRoleNames.SuperAdmin)]
[Route("api/v1/admin/mail")]
public sealed class MailController(IEmailSender sender) : PublicController
{
    /// <summary>Отправить фиксированное тестовое письмо на указанный адрес.</summary>
    [HttpPost("test")]
    public async Task<IActionResult> SendTest(TestEmailRequest request, CancellationToken cancellationToken)
    {
        var id = await sender.SendAsync(request.To, "CyberBackup: проверка почты",
            "Тестовое письмо CyberBackup. Отправка почты на стенде работает.", cancellationToken);
        return Ok(new { messageId = id, status = "accepted" });
    }
}

public sealed record TestEmailRequest([Required, EmailAddress] string To);
