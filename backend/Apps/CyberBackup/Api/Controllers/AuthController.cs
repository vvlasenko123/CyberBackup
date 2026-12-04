using Api.Auth;
using Api.Controllers.Models.Request;
using Api.Errors;
using Api.Extensions;
using Application.Abstractions.Services.Auth;
using Application.Abstractions.UseCases.Auth.Contracts;
using Application.DTO.Auth;
using AutoMapper;
using Infrastructure.Core.Controllers.Public;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;
using Security.Auth.Admin.Constants;

namespace Api.Controllers;

/// <summary>
/// Контроллер авторизации.
/// </summary>
[ApiController]
[Route("auth")]
public sealed class AuthController : PublicController
{
    private readonly IRefreshSessionUseCaseManager _sessions;
    private readonly ICookieManager _cookies;
    private readonly IMapper _mapper;
    private readonly IRegisterUseCaseManager _registerUseCaseManager;
    private readonly ILoginUseCaseManager _loginUseCaseManager;
    private readonly AuthCookieOptions _cookieOptions;

    /// <summary>
    /// Контроллер с атрибутами auth-cookie из конфигурации (<see cref="AuthCookieOptions"/>)
    /// </summary>
    public AuthController(
        IMapper mapper,
        IRegisterUseCaseManager registerUseCaseManager,
        ILoginUseCaseManager loginUseCaseManager,
        IRefreshSessionUseCaseManager sessions,
        ICookieManager cookies,
        IOptions<AuthCookieOptions> cookieOptions)
    {
        _cookieOptions = cookieOptions.Value;
        _sessions = sessions;
        _cookies = cookies;
        _mapper = mapper;
        _registerUseCaseManager = registerUseCaseManager;
        _loginUseCaseManager = loginUseCaseManager;
    }

    /// <summary>Продлить сессию по HttpOnly refresh-cookie: выдаёт новую пару токенов, старый refresh token больше не действует.</summary>
    [HttpPost("refresh")]
    [Consumes("application/json")]
    [AppendLoginCookies]
    public async Task<IActionResult> Refresh(CancellationToken cancellationToken)
    {
        var token = _cookies.GetRequestCookie(HttpContext, AuthCookieNames.RefreshToken);
        var result = await _sessions.Execute(token ?? string.Empty, cancellationToken);
        Response.Headers.CacheControl = "no-store";
        return result is null ? Unauthorized(ApiErrors.SessionExpired) : Ok(result);
    }

    /// <summary>Завершить сессию и удалить auth-cookie.</summary>
    [HttpPost("logout")]
    [Consumes("application/json")]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        var token = _cookies.GetRequestCookie(HttpContext, AuthCookieNames.RefreshToken);
        await _sessions.Logout(token ?? string.Empty, cancellationToken);
        // Удаление с теми же атрибутами, с которыми cookie выставлены, иначе браузер его не применит
        var options = _cookieOptions.Create();
        _cookies.DeleteCookie(HttpContext, AuthCookieNames.AccessToken, options);
        _cookies.DeleteCookie(HttpContext, AuthCookieNames.RefreshToken, options);
        return NoContent();
    }

    /// <summary>
    /// Регистрация студента. Ответ одинаков для нового и уже занятого адреса (202, без токена),
    /// частота ограничена по IP (<see cref="RegisterRateLimit"/>).
    /// </summary>
    [HttpPost("register")]
    [EnableRateLimiting(RegisterRateLimit.PolicyName)]
    public async Task<IActionResult> Register(
        RegisterRequest request,
        CancellationToken cancellationToken)
    {
        var dto = _mapper.Map<RegisterRequestDto>(request);
        await _registerUseCaseManager.Execute(dto, cancellationToken);

        return Accepted(new { message = RegisterAcceptedMessage });
    }

    private const string RegisterAcceptedMessage =
        "Заявка на регистрацию принята. Войдите с указанной почтой и паролем";
    
    /// <summary>
    /// Вход пользователя.
    /// </summary>
    [HttpPost("login")]
    [AppendLoginCookies]
    public async Task<IActionResult> Login(
        LoginRequest request,
        CancellationToken cancellationToken)
    {
        var dto = _mapper.Map<LoginRequestDto>(request);
        LoginResultDto result;
        try
        {
            result = await _loginUseCaseManager.Execute(dto, cancellationToken);
        }
        catch (InvalidPasswordAttemptException ex)
        {
            // Блокировку после серии неверных попыток (429) отдаёт глобальный обработчик ошибок
            return Unauthorized(PasswordAttemptResponses.Invalid(PasswordAttemptResponses.InvalidCredentials, ex));
        }

        return Ok(result);
    }
}