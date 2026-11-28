using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Tests.Support;
using Application.Abstractions.Services.Auth.Contracts;
using Application.DTO.Auth;
using Domain.Auth;
using Domain.User;
using Domain.User.Enums;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Api.Tests;

public sealed class AuthSessionTests : IDisposable
{
    private readonly AuthTestHost _app = new();

    [Theory]
    [InlineData(UserRole.Student, "student")]
    [InlineData(UserRole.Teacher, "teacher")]
    [InlineData(UserRole.Admin, "admin")]
    [InlineData(UserRole.SuperAdmin, "superadmin")]
    public async Task Login_issues_valid_access_token_and_persists_only_refresh_hash(UserRole role, string claim)
    {
        SetUser(role, mustChange: true);
        using var response = await Login();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("mustChangePassword").GetBoolean());
        Assert.False(json.TryGetProperty("refreshToken", out _));
        var token = json.GetProperty("accessToken").GetString()!;
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
        Assert.Equal(_app.User.Id.ToString(), jwt.Subject);
        Assert.Equal(claim, jwt.Claims.Single(c => c.Type == "role").Value);
        var cookie = Cookie(response, "refresh_token");
        var refresh = _app.Host.Services.GetRequiredService<IRefreshTokenService>();
        var stored = Assert.Single(_app.Sessions).Value;
        Assert.Equal(refresh.Hash(cookie.Split('=', 2)[1]), stored.TokenHash);
        Assert.DoesNotContain(stored.TokenHash, cookie);
        Assert.Equal(stored.SessionId.ToString(), jwt.Claims.Single(c => c.Type == "sid").Value);
        foreach (var header in response.Headers.GetValues("Set-Cookie"))
        {
            Assert.Contains("httponly", header, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("secure", header, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=none", header, StringComparison.OrdinalIgnoreCase);
        }
        using var request = Authorized("/public/api/v1/notifications", token);
        Assert.Equal(HttpStatusCode.OK, (await _app.Client.SendAsync(request)).StatusCode);
    }

    [Theory]
    [InlineData("user@example.com", "wrong")]
    [InlineData("unknown@example.com", AuthTestHost.Password)]
    public async Task Invalid_credentials_do_not_create_session_or_cookies(string email, string password)
    {
        using var response = await _app.Client.PostAsJsonAsync("/public/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Empty(_app.Sessions);
    }

    [Fact]
    public async Task Deactivated_account_cannot_login()
    {
        SetUser(UserRole.Student, active: false);
        using var response = await Login();
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(_app.Sessions);
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("future")]
    [InlineData("signature")]
    [InlineData("issuer")]
    [InlineData("audience")]
    [InlineData("malformed")]
    public async Task Invalid_access_token_is_rejected_before_accessing_notifications(string kind)
    {
        using var request = Authorized("/public/api/v1/notifications", kind == "malformed" ? "broken" : _app.Token(kind: kind));
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.Client.SendAsync(request)).StatusCode);
        _app.Notifications.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("student", HttpStatusCode.Forbidden)]
    [InlineData("teacher", HttpStatusCode.Forbidden)]
    [InlineData("admin", HttpStatusCode.OK)]
    [InlineData("superadmin", HttpStatusCode.OK)]
    public async Task Administrative_endpoint_enforces_roles(string role, HttpStatusCode expected)
    {
        using var request = Authorized("/public/api/v1/admin/groups", _app.Token(role));
        Assert.Equal(expected, (await _app.Client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Access_cookie_is_supported_but_explicit_bearer_has_priority()
    {
        using var cookieOnly = new HttpRequestMessage(HttpMethod.Get, "/public/api/v1/notifications");
        cookieOnly.Headers.Add("Cookie", "access_token=" + _app.Token());
        Assert.Equal(HttpStatusCode.OK, (await _app.Client.SendAsync(cookieOnly)).StatusCode);
        using var request = Authorized("/public/api/v1/admin/groups", _app.Token("student"));
        request.Headers.Add("Cookie", "access_token=" + _app.Token("admin"));
        Assert.Equal(HttpStatusCode.Forbidden, (await _app.Client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Refresh_works_after_access_expiry_preserving_session_and_loading_current_permissions()
    {
        using var login = await Login();
        var cookie = Cookie(login, "refresh_token");
        var oldSession = Assert.Single(_app.Sessions).Value;
        SetUser(UserRole.Teacher, mustChange: true);
        using var request = Refresh(cookie);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _app.Token(kind: "expired"));
        using var response = await _app.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(json.TryGetProperty("refreshToken", out _));
        Assert.True(json.GetProperty("mustChangePassword").GetBoolean());
        var token = new JwtSecurityTokenHandler().ReadJwtToken(json.GetProperty("accessToken").GetString()!);
        Assert.Equal("teacher", token.Claims.Single(c => c.Type == "role").Value);
        Assert.Equal(oldSession.SessionId.ToString(), token.Claims.Single(c => c.Type == "sid").Value);
        Assert.Equal(cookie, Cookie(response, "refresh_token"));
        _app.Tokens.Verify(x => x.ExtendAsync(oldSession.TokenHash, It.IsAny<DateTimeOffset>(),
            It.Is<DateTimeOffset>(expiry => expiry > DateTimeOffset.UtcNow.AddDays(6)), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("unknown")]
    [InlineData("expired")]
    [InlineData("inactive")]
    [InlineData("deleted")]
    public async Task Refresh_rejects_invalid_session_without_issuing_cookies(string kind)
    {
        using var login = await Login();
        var cookie = Cookie(login, "refresh_token");
        if (kind == "missing") cookie = "";
        if (kind == "unknown") cookie = "refresh_token=unknown";
        if (kind == "expired") {
            var (hash, old) = Assert.Single(_app.Sessions);
            _app.Sessions[hash] = new RefreshTokenModel(old.Id, old.UserId, hash, old.SessionId,
                DateTimeOffset.UtcNow.AddDays(-8), DateTimeOffset.UtcNow.AddDays(-1));
        }
        if (kind == "inactive") SetUser(UserRole.Student, active: false);
        if (kind == "deleted") _app.Users.Setup(x => x.GetByIdAsync(_app.User.Id, It.IsAny<CancellationToken>())).ReturnsAsync((UserModel?)null);
        using var request = Refresh(cookie);
        using var response = await _app.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Logout_deletes_cookies_and_prevents_refresh_and_can_be_repeated()
    {
        using var login = await Login();
        var cookie = Cookie(login, "refresh_token");
        for (var attempt = 0; attempt < 2; attempt++) {
            using var logout = Refresh(cookie, "logout");
            using var response = await _app.Client.SendAsync(logout);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            var headers = response.Headers.GetValues("Set-Cookie").ToArray();
            Assert.Contains(headers, x => x.StartsWith("access_token=;") && x.Contains("1970"));
            Assert.Contains(headers, x => x.StartsWith("refresh_token=;") && x.Contains("1970"));
        }
        using var refresh = Refresh(cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.Client.SendAsync(refresh)).StatusCode);
    }

    private Task<HttpResponseMessage> Login() => _app.Client.PostAsJsonAsync("/public/auth/login",
        new { email = _app.User.Email.Value, password = AuthTestHost.Password });
    private static HttpRequestMessage Authorized(string path, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }
    private static HttpRequestMessage Refresh(string cookie, string action = "refresh")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/public/auth/" + action) { Content = JsonContent.Create(new { }) };
        if (cookie.Length > 0) request.Headers.Add("Cookie", cookie);
        return request;
    }
    private static string Cookie(HttpResponseMessage response, string name) =>
        response.Headers.GetValues("Set-Cookie").Single(x => x.StartsWith(name + "=")).Split(';')[0];
    private void SetUser(UserRole role, bool active = true, bool mustChange = false)
    {
        var user = _app.User;
        _app.User = new UserModel(user.Id, user.Email, user.FullName, user.Password, role, active, mustChange,
            user.CreatedBy, user.CreatedAt, user.UpdatedAt, user.AvatarPath, user.AvatarUpdatedAt, user.Phone, user.Telegram, user.Vk);
    }
    public void Dispose() => _app.Dispose();
}
