using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Tests.Support;
using Application.Abstractions.Services.Auth;
using Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Api.Tests;

/// <summary>
/// HTTP-контракт восстановления пароля и подтверждения адреса (CB-20) через настоящий конвейер StartUp.Configure
/// </summary>
public sealed class PasswordRecoveryApiTests : IDisposable
{
    private const string NewPassword = "Brand-new-pass-1";

    private readonly AuthTestHost _app = new();

    private Task<HttpResponseMessage> Forgot(string email) =>
        _app.Client.PostAsJsonAsync("/public/auth/password/forgot", new { email });

    private Task<HttpResponseMessage> Reset(string token, string password = NewPassword) =>
        _app.Client.PostAsJsonAsync("/public/auth/password/reset", new { token, newPassword = password });

    private Task<HttpResponseMessage> Validate(string token) =>
        _app.Client.GetAsync("/public/auth/password/reset/validate?token=" + Uri.EscapeDataString(token));

    private Task<HttpResponseMessage> Login(string password) => _app.Client.PostAsJsonAsync("/public/auth/login",
        new { email = _app.User.Email.Value, password });

    private string LastToken()
    {
        var mail = _app.Accounts.Outbox.Last();
        const string marker = "#token=";
        var start = mail.TextBody.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        return mail.TextBody.Substring(start, AccountTokens.TokenLength);
    }

    private static async Task<string> Code(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;

    [Fact]
    public async Task Forgot_answers_the_same_for_existing_and_unknown_address()
    {
        using var existing = await Forgot(_app.User.Email.Value);
        using var unknown = await Forgot("nobody@example.com");

        Assert.Equal(HttpStatusCode.Accepted, existing.StatusCode);
        Assert.Equal(existing.StatusCode, unknown.StatusCode);
        Assert.Equal(await existing.Content.ReadAsStringAsync(), await unknown.Content.ReadAsStringAsync());
        Assert.True(existing.Headers.CacheControl!.NoStore);
        var mail = Assert.Single(_app.Accounts.Outbox);
        Assert.Equal(_app.User.Email.Value, mail.Recipient);
        Assert.StartsWith("https://neolab.test/reset-password#token=", mail.TextBody[mail.TextBody.IndexOf("https://", StringComparison.Ordinal)..]);
    }

    [Fact]
    public async Task Link_ignores_the_request_host_header()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/public/auth/password/forgot")
        {
            Content = JsonContent.Create(new { email = _app.User.Email.Value })
        };
        request.Headers.Host = "evil.example.com";
        request.Headers.Add("X-Forwarded-Host", "evil.example.com");

        using var response = await _app.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var mail = Assert.Single(_app.Accounts.Outbox);
        Assert.DoesNotContain("evil.example.com", mail.HtmlBody);
        Assert.Contains("https://neolab.test/reset-password#token=", mail.HtmlBody);
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("")]
    public async Task Forgot_rejects_malformed_address(string email)
    {
        using var response = await Forgot(email);

        // Формат тела ошибки модели задаёт StartUp.ConfigureServices, которого в тестовом хосте нет
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_app.Accounts.Outbox);
    }

    [Fact]
    public async Task Fourth_request_for_an_address_within_an_hour_gets_429()
    {
        for (var i = 0; i < 3; i++)
        {
            using var allowed = await Forgot("nobody@example.com");
            Assert.Equal(HttpStatusCode.Accepted, allowed.StatusCode);
        }

        using var limited = await Forgot("NOBODY@example.com");

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        var body = await limited.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("auth.rate_limited", body.GetProperty("code").GetString());
        Assert.InRange(body.GetProperty("retryAfterSeconds").GetInt32(), 1, 3600);
    }

    [Fact]
    public async Task Reset_by_link_changes_password_revokes_sessions_and_burns_the_link()
    {
        using var oldLogin = await Login(AuthTestHost.Password);
        Assert.Equal(HttpStatusCode.OK, oldLogin.StatusCode);
        var oldRefresh = oldLogin.Headers.GetValues("Set-Cookie").Single(x => x.StartsWith("refresh_token=")).Split(';')[0];
        await Forgot(_app.User.Email.Value);
        var token = LastToken();

        using var valid = await Validate(token);
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        var state = await valid.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("valid", state.GetProperty("status").GetString());
        Assert.Equal(_app.Clock.GetUtcNow().AddMinutes(30), state.GetProperty("expiresAt").GetDateTimeOffset());

        using var reset = await Reset(token);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        using var refresh = new HttpRequestMessage(HttpMethod.Post, "/public/auth/refresh") { Content = JsonContent.Create(new { }) };
        refresh.Headers.Add("Cookie", oldRefresh);
        using var refreshed = await _app.Client.SendAsync(refresh);
        Assert.Equal(HttpStatusCode.Unauthorized, refreshed.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(AuthTestHost.Password)).StatusCode);
        using var newLogin = await Login(NewPassword);
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
        Assert.False((await newLogin.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("mustChangePassword").GetBoolean());

        using var again = await Reset(token, "Another-pass-2");
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Equal("auth.link_used", await Code(again));
        using var usedCheck = await Validate(token);
        Assert.Equal("auth.link_used", await Code(usedCheck));
    }

    [Fact]
    public async Task Expired_link_is_rejected()
    {
        await Forgot(_app.User.Email.Value);
        var token = LastToken();
        _app.Clock.Advance(TimeSpan.FromMinutes(31));

        using var check = await Validate(token);
        using var reset = await Reset(token);

        Assert.Equal(HttpStatusCode.BadRequest, check.StatusCode);
        Assert.Equal("auth.link_expired", await Code(check));
        Assert.Equal("auth.link_expired", await Code(reset));
        Assert.Equal(HttpStatusCode.OK, (await Login(AuthTestHost.Password)).StatusCode);
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task Unknown_link_is_rejected(string token)
    {
        using var check = await Validate(token);
        using var reset = await Reset(token);

        Assert.Equal("auth.link_invalid", await Code(check));
        Assert.Equal(HttpStatusCode.BadRequest, reset.StatusCode);
        Assert.Equal("auth.link_invalid", await Code(reset));
    }

    [Fact]
    public async Task Link_of_another_purpose_or_user_cannot_reset_this_password()
    {
        var other = _app.Accounts.AddUser("other@example.com");
        other.EmailConfirmedAtUtc = null;
        await _app.Host.Services.CreateScope().ServiceProvider.GetRequiredService<IEmailConfirmationService>()
            .SendAsync(other.Id, default);
        var confirmationToken = LastToken();

        using var reset = await Reset(confirmationToken);

        Assert.Equal("auth.link_invalid", await Code(reset));
        Assert.Null(other.PasswordHash);
        Assert.Equal(HttpStatusCode.OK, (await Login(AuthTestHost.Password)).StatusCode);
    }

    [Theory]
    [InlineData("short")]
    [InlineData("1234567")]
    public async Task Weak_password_is_rejected_and_link_stays_valid(string password)
    {
        await Forgot(_app.User.Email.Value);
        var token = LastToken();

        using var reset = await Reset(token, password);

        Assert.Equal(HttpStatusCode.BadRequest, reset.StatusCode);
        Assert.Equal("password.invalid", await Code(reset));
        Assert.Equal(HttpStatusCode.OK, (await Validate(token)).StatusCode);
    }

    [Fact]
    public async Task Email_confirmation_by_link_and_resend_rules()
    {
        var account = _app.Accounts.Users.Single(x => x.Id == _app.User.Id);
        account.EmailConfirmedAtUtc = null;

        using var anonymous = await _app.Client.PostAsJsonAsync("/public/auth/email/confirmation/resend", new { });
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        using var resend = new HttpRequestMessage(HttpMethod.Post, "/public/auth/email/confirmation/resend")
        {
            Content = JsonContent.Create(new { })
        };
        resend.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _app.Token());
        Assert.Equal(HttpStatusCode.Accepted, (await _app.Client.SendAsync(resend)).StatusCode);
        var token = LastToken();
        Assert.Contains("https://neolab.test/confirm-email#token=", _app.Accounts.Outbox.Last().TextBody);

        using var confirm = await _app.Client.PostAsJsonAsync("/public/auth/email/confirm", new { token });
        Assert.Equal(HttpStatusCode.NoContent, confirm.StatusCode);
        Assert.NotNull(account.EmailConfirmedAtUtc);

        using var reused = await _app.Client.PostAsJsonAsync("/public/auth/email/confirm", new { token });
        Assert.Equal("auth.link_used", await Code(reused));

        using var again = new HttpRequestMessage(HttpMethod.Post, "/public/auth/email/confirmation/resend")
        {
            Content = JsonContent.Create(new { })
        };
        again.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _app.Token());
        using var confirmed = await _app.Client.SendAsync(again);
        Assert.Equal(HttpStatusCode.Conflict, confirmed.StatusCode);
        Assert.Equal("auth.email_already_confirmed", await Code(confirmed));
    }

    [Fact]
    public async Task Unconfirmed_address_cannot_request_reset_but_can_still_log_in()
    {
        _app.Accounts.Users.Single(x => x.Id == _app.User.Id).EmailConfirmedAtUtc = null;

        using var forgot = await Forgot(_app.User.Email.Value);

        Assert.Equal(HttpStatusCode.Accepted, forgot.StatusCode);
        Assert.Empty(_app.Accounts.Outbox);
        Assert.Equal(HttpStatusCode.OK, (await Login(AuthTestHost.Password)).StatusCode);
    }

    public void Dispose() => _app.Dispose();
}
