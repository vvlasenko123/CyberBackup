using Api.Auth;
using Api.Controllers;
using Api.Controllers.Models.Response;
using Application.Abstractions.UseCases.Auth.Contracts;
using Application.DTO.Auth;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace Tests;

/// <summary>
/// Атрибуты auth-cookie из конфигурации: по умолчанию Secure + SameSite=None, для http dev-стенда — Secure=false + Lax
/// только в Development
/// </summary>
public sealed class AuthCookieOptionsTests
{
    [Theory]
    [InlineData("Production", true, SameSiteMode.None, true)]
    [InlineData("Production", false, SameSiteMode.Lax, false)]
    [InlineData("Staging", false, SameSiteMode.Lax, false)]
    [InlineData("Development", false, SameSiteMode.Lax, true)]
    [InlineData("Development", false, SameSiteMode.None, false)]
    [InlineData("Development", true, SameSiteMode.Strict, true)]
    [InlineData("Production", true, SameSiteMode.Unspecified, false)]
    public void Options_are_validated_per_environment(string environment, bool secure, SameSiteMode sameSite, bool valid)
    {
        var validator = new AuthCookieOptionsValidator(new Environment(environment));
        var options = new AuthCookieOptions { Secure = secure, SameSite = sameSite };

        Assert.Equal(valid, validator.Validate(null, options).Succeeded);
    }

    [Fact]
    public void Defaults_keep_secure_cross_site_cookies()
    {
        var cookie = new AuthCookieOptions().Create(DateTimeOffset.UtcNow.AddMinutes(5));

        Assert.True(cookie.Secure);
        Assert.True(cookie.HttpOnly);
        Assert.Equal(SameSiteMode.None, cookie.SameSite);
        Assert.Equal("/", cookie.Path);
    }

    [Theory]
    [InlineData(true, SameSiteMode.None)]
    [InlineData(false, SameSiteMode.Lax)]
    public async Task Login_cookies_and_logout_use_configured_attributes(bool secure, SameSiteMode sameSite)
    {
        var options = Options.Create(new AuthCookieOptions { Secure = secure, SameSite = sameSite });
        var cookies = new ChunkingCookieManager();
        var http = new DefaultHttpContext();
        var actionContext = new ActionContext(http, new RouteData(), new ActionDescriptor());
        var result = new OkObjectResult(new LoginResultDto(Guid.NewGuid(), "access", "refresh",
            DateTimeOffset.UtcNow.AddMinutes(15), DateTimeOffset.UtcNow.AddDays(7), false));
        var context = new ResultExecutingContext(actionContext, [], result, new object());

        await new AppendLoginCookiesFilter(cookies, options).OnResultExecutionAsync(context,
            () => Task.FromResult(new ResultExecutedContext(actionContext, [], context.Result, new object())));

        var set = http.Response.Headers.SetCookie.ToArray();
        Assert.Equal(2, set.Length);
        Assert.All(set, header =>
        {
            Assert.Contains("httponly", header, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=" + sameSite.ToString().ToLowerInvariant(), header, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(secure, header!.Contains("secure", StringComparison.OrdinalIgnoreCase));
        });
        Assert.IsType<LoginResponse>(Assert.IsType<OkObjectResult>(context.Result).Value);

        var logoutHttp = new DefaultHttpContext();
        var controller = new AuthController(null!, null!, null!, new NoSessions(), cookies, options)
        {
            ControllerContext = new ControllerContext { HttpContext = logoutHttp }
        };
        await controller.Logout(default);

        var deleted = logoutHttp.Response.Headers.SetCookie.ToArray();
        Assert.Equal(2, deleted.Length);
        Assert.All(deleted, header =>
        {
            Assert.Contains("expires=Thu, 01 Jan 1970", header);
            Assert.Contains("samesite=" + sameSite.ToString().ToLowerInvariant(), header, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(secure, header!.Contains("secure", StringComparison.OrdinalIgnoreCase));
        });
    }

    private sealed class Environment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Api";
        public string ContentRootPath { get; set; } = "/";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class NoSessions : IRefreshSessionUseCaseManager
    {
        public Task<LoginResultDto?> Execute(string refreshToken, CancellationToken cancellationToken) =>
            Task.FromResult<LoginResultDto?>(null);

        public Task Logout(string refreshToken, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
