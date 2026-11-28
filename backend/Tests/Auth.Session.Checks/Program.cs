using Api.Auth;
using Api.Controllers;
using Api.Controllers.Models.Response;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using System.IdentityModel.Tokens.Jwt;
using Application.Abstractions.UseCases.Auth;
using Application.DTO.Auth;
using Dapper;
using Domain.Auth;
using Domain.User;
using Domain.User.Enums;
using Domain.User.ValueObjects;
using Infrastructure.Auth.Options;
using Infrastructure.Auth.Services;
using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Repositories;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Npgsql;

// Run against a disposable PostgreSQL database; each run uses an isolated schema.
var connectionString = Environment.GetEnvironmentVariable("CYBERBACKUP_TEST_POSTGRES")
    ?? throw new InvalidOperationException("Set CYBERBACKUP_TEST_POSTGRES to a test PostgreSQL connection string.");
var schema = "auth_checks_" + Guid.NewGuid().ToString("N");
await using var admin = new NpgsqlConnection(connectionString);
await admin.OpenAsync();
await admin.ExecuteAsync($"CREATE SCHEMA {schema}");
try
{
    var builder = new NpgsqlConnectionStringBuilder(connectionString) { SearchPath = schema };
    var db = new TestConnection(builder.ConnectionString);
    await db.ExecuteAsync("""
        CREATE TABLE users (
            id uuid PRIMARY KEY, email text, full_name text, password text, role integer,
            is_active boolean, must_change_password boolean, created_by uuid,
            created_at timestamptz, updated_at timestamptz);
        CREATE TABLE refresh_tokens (
            id uuid PRIMARY KEY, user_id uuid REFERENCES users(id), token_hash text UNIQUE,
            session_id uuid, created_at_utc timestamptz, expires_at_utc timestamptz,
            revoked_at_utc timestamptz, replaced_by_token_id uuid);
        """, null, default);
    var users = new UserRepository(db);
    var tokens = new RefreshTokenRepository(db);
    var refreshTokens = new RefreshTokenService(Options.Create(new RefreshTokenOptions { LifetimeDays = 7 }));
    var jwt = new JwtService(Options.Create(new JwtOptions {
        Issuer = "test", Audience = "test", SigningKey = new string('x', 64), AccessTokenLifetimeMinutes = 15,
    }), new HttpContextAccessor());
    var defaults = new AuthTokenDefaultsService(Options.Create(new AuthTokenOptions { ClientId = "web", Scopes = ["api"] }));
    var sessions = new RefreshSessionUseCaseManager(tokens, users, refreshTokens, jwt, defaults);
    var now = DateTimeOffset.UtcNow;
    var userId = Guid.NewGuid();
    var sessionId = Guid.NewGuid();
    await users.CreateUserAsync(new UserModel(userId, new Email("test@example.com"), new FullName("Test User"),
        new PasswordHash("hash"), UserRole.Teacher, true, true, null, now, now), default);

    async Task<string> CreateToken(DateTimeOffset expiry)
    {
        var generated = refreshTokens.GenerateRefreshToken(now);
        await tokens.CreateRefreshTokenAsync(new RefreshTokenModel(Guid.NewGuid(), userId,
            generated.RefreshTokenHash, sessionId, now, expiry), default);
        return generated.RefreshToken;
    }
    var token = await CreateToken(now.AddMinutes(1));
    var result = await sessions.Execute(token, default);
    Check(result is not null, "active refresh token accepted");
    Check(result!.RefreshToken == token, "refresh token remains usable by other tabs");
    Check(result.RefreshTokenExpiresAtUtc > now.AddDays(6), "session gets a sliding expiry");
    Check(result.MustChangePassword, "current password-change requirement returned");
    var payload = new JwtSecurityTokenHandler().ReadJwtToken(result.AccessToken);
    Check(payload.Subject == userId.ToString(), "new access token belongs to the user");
    Check(payload.Claims.Any(c => c.Type == AuthClaimNames.SessionId && c.Value == sessionId.ToString()), "session id preserved");
    Check(payload.Claims.Any(c => c.Type == "role" && c.Value == "teacher"), "current role used");

    var http = new DefaultHttpContext();
    http.Request.Headers.Cookie = $"refresh_token={token}";
    var cookies = new ChunkingCookieManager();
    var controller = new AuthController(null!, null!, null!, sessions, cookies) {
        ControllerContext = new ControllerContext { HttpContext = http },
    };
    var actionResult = await controller.Refresh(default);
    Check(actionResult is OkObjectResult, "refresh endpoint accepts HttpOnly cookie");
    Check(http.Response.Headers.CacheControl == "no-store", "refresh response cannot be cached");
    var actionContext = new ActionContext(http, new RouteData(), new ActionDescriptor());
    var resultContext = new ResultExecutingContext(actionContext, [], actionResult, controller);
    await new AppendLoginCookiesFilter(cookies).OnResultExecutionAsync(resultContext,
        () => Task.FromResult(new ResultExecutedContext(actionContext, [], resultContext.Result, controller)));
    Check(resultContext.Result is OkObjectResult { Value: LoginResponse }, "only public auth response is returned");
    var setCookies = http.Response.Headers.SetCookie.ToString();
    Check(setCookies.Contains("refresh_token=") && setCookies.Contains("access_token="), "both auth cookies renewed");
    Check(setCookies.Contains("httponly") && setCookies.Contains("secure"), "auth cookies remain protected");

    var parallel = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => sessions.Execute(token, default)));
    Check(parallel.All(x => x is not null), "concurrent tabs can extend the same session");
    Check(await sessions.Execute("", default) is null, "missing token rejected");
    Check(await sessions.Execute("unknown", default) is null, "unknown token rejected");
    var expired = await CreateToken(now.AddSeconds(-1));
    Check(await sessions.Execute(expired, default) is null, "expired token rejected");
    await controller.Logout(default);
    Check(http.Response.Headers.SetCookie.ToString().Contains("expires=Thu, 01 Jan 1970"), "logout deletes cookies");
    Check(await sessions.Execute(token, default) is null, "logout prevents further refresh");
    await sessions.Logout(token, default);
    Check(await sessions.Execute(token, default) is null, "logout is idempotent");
    var inactive = await CreateToken(now.AddDays(1));
    await db.ExecuteAsync("UPDATE users SET is_active = false WHERE id = @Id", new { Id = userId }, default);
    Check(await sessions.Execute(inactive, default) is null, "inactive user rejected");
    Console.WriteLine("Passed: session extension, JWT claims, concurrent tabs, missing/unknown/expired/revoked tokens, inactive account.");
}
finally
{
    await admin.ExecuteAsync($"DROP SCHEMA {schema} CASCADE");
}

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("Failed: " + message);
}

sealed class TestConnection(string connectionString) : IAsyncDbConnection
{
    public async Task<NpgsqlConnection> CreateConnectionAsync(CancellationToken token)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(token);
        return connection;
    }
    public async Task<int> ExecuteAsync(string sql, object? param, CancellationToken cancellationToken)
    {
        await using var connection = await CreateConnectionAsync(cancellationToken);
        return await connection.ExecuteAsync(new CommandDefinition(sql, param, cancellationToken: cancellationToken));
    }
    public async Task<IReadOnlyCollection<T>> QueryAsync<T>(string sql, object? param, CancellationToken cancellationToken)
    {
        await using var connection = await CreateConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<T>(new CommandDefinition(sql, param, cancellationToken: cancellationToken))).ToList();
    }
    public async Task<T?> QueryFirstOrDefaultAsync<T>(string sql, object? param, CancellationToken cancellationToken)
    {
        await using var connection = await CreateConnectionAsync(cancellationToken);
        return await connection.QueryFirstOrDefaultAsync<T>(new CommandDefinition(sql, param, cancellationToken: cancellationToken));
    }
}
