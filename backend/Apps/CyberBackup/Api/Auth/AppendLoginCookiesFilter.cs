using Api.Controllers.Models.Response;
using Application.DTO.Auth;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace Api.Auth;

/// <summary>
/// Фильтр добавления auth-cookie после успешного входа.
/// </summary>
public sealed class AppendLoginCookiesFilter : IAsyncResultFilter
{
    private readonly ICookieManager _cookieManager;
    private readonly AuthCookieOptions _options;

    /// <summary>
    /// Фильтр с атрибутами cookie из конфигурации (<see cref="AuthCookieOptions"/>)
    /// </summary>
    public AppendLoginCookiesFilter(ICookieManager cookieManager, IOptions<AuthCookieOptions> options)
    {
        _cookieManager = cookieManager;
        _options = options.Value;
    }

    /// <inheritdoc />
    public async Task OnResultExecutionAsync(
        ResultExecutingContext context,
        ResultExecutionDelegate next)
    {
        if (context.Result is not ObjectResult { Value: LoginResultDto result })
        {
            await next();
            return;
        }

        _cookieManager.AppendResponseCookie(
            context.HttpContext,
            AuthCookieNames.AccessToken,
            result.AccessToken,
            _options.Create(result.ExpiresAt));

        _cookieManager.AppendResponseCookie(
            context.HttpContext,
            AuthCookieNames.RefreshToken,
            result.RefreshToken,
            _options.Create(result.RefreshTokenExpiresAtUtc));

        context.Result = new OkObjectResult(new LoginResponse(
            AccessToken: result.AccessToken,
            ExpiresAt: result.ExpiresAt,
            MustChangePassword: result.MustChangePassword));

        await next();
    }
}