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
using Domain.Calendar;
using Domain.User;
using Domain.User.Enums;
using Domain.User.ValueObjects;
using Infrastructure.Auth.Options;
using Infrastructure.Auth.Services;
using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Repositories;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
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
            created_at timestamptz, updated_at timestamptz,
            avatar_path text, avatar_updated_at timestamptz, phone text, telegram text, vk text, about text);
        CREATE TABLE refresh_tokens (
            id uuid PRIMARY KEY, user_id uuid NOT NULL REFERENCES users(id) ON DELETE CASCADE,
            token_hash varchar(512) NOT NULL UNIQUE, session_id uuid NOT NULL,
            created_at_utc timestamptz NOT NULL, expires_at_utc timestamptz NOT NULL,
            revoked_at_utc timestamptz NULL,
            replaced_by_token_id uuid NULL REFERENCES refresh_tokens(id) ON DELETE SET NULL);
        CREATE INDEX ix_refresh_tokens_user_id ON refresh_tokens(user_id);
        CREATE INDEX ix_refresh_tokens_session_id ON refresh_tokens(session_id);
        -- AddActiveRefreshTokensIndex_202612010601
        CREATE INDEX IF NOT EXISTS ix_refresh_tokens_user_id_active
            ON refresh_tokens(user_id) WHERE revoked_at_utc IS NULL;
        """, null, default);
    var users = new UserRepository(db);
    var tokens = new RefreshTokenRepository(db);
    var refreshTokens = new RefreshTokenService(Options.Create(new RefreshTokenOptions { LifetimeDays = 7 }));
    var jwt = new JwtService(Options.Create(new JwtOptions {
        Issuer = "test", Audience = "test", SigningKey = new string('x', 64), AccessTokenLifetimeMinutes = 15,
    }), new HttpContextAccessor());
    var defaults = new AuthTokenDefaultsService(Options.Create(new AuthTokenOptions { ClientId = "web", Scopes = ["api"] }));
    var sessions = new RefreshSessionUseCaseManager(tokens, users, refreshTokens, jwt, defaults,
        NullLogger<RefreshSessionUseCaseManager>.Instance);
    var now = DateTimeOffset.UtcNow;
    var userId = Guid.NewGuid();
    var sessionId = Guid.NewGuid();
    await users.CreateUserAsync(new UserModel(userId, new Email("test@example.com"), new FullName("Test User"),
        new PasswordHash("hash"), UserRole.Teacher, true, true, null, now, now, null, null, null, null, null), default);

    async Task<string> CreateToken(DateTimeOffset expiry, Guid? session = null, Guid? owner = null)
    {
        var generated = refreshTokens.GenerateRefreshToken(now);
        await tokens.CreateRefreshTokenAsync(new RefreshTokenModel(Guid.NewGuid(), owner ?? userId,
            generated.RefreshTokenHash, session ?? sessionId, now, expiry), default);
        return generated.RefreshToken;
    }
    async Task<bool> IsActive(string refreshToken) => await db.QueryFirstOrDefaultAsync<bool>(
        "SELECT revoked_at_utc IS NULL AND expires_at_utc > now() FROM refresh_tokens WHERE token_hash = @Hash",
        new { Hash = refreshTokens.Hash(refreshToken) }, default);
    var token = await CreateToken(now.AddMinutes(1));
    var result = await sessions.Execute(token, default);
    Check(result is not null, "active refresh token accepted");
    Check(result!.RefreshToken != token, "refresh issues a new refresh token");
    Check(!await IsActive(token), "presented refresh token is revoked after rotation");
    Check(await IsActive(result.RefreshToken), "rotated refresh token is active");
    var chain = await db.QueryFirstOrDefaultAsync<bool>("""
        SELECT old.replaced_by_token_id = fresh.id AND old.session_id = fresh.session_id
        FROM refresh_tokens old JOIN refresh_tokens fresh ON fresh.token_hash = @Fresh
        WHERE old.token_hash = @Old
        """, new { Old = refreshTokens.Hash(token), Fresh = refreshTokens.Hash(result.RefreshToken) }, default);
    Check(chain, "old token references its replacement within the same session");
    Check(result.RefreshTokenExpiresAtUtc > now.AddDays(6), "session gets a sliding expiry");
    Check(result.MustChangePassword, "current password-change requirement returned");
    var payload = new JwtSecurityTokenHandler().ReadJwtToken(result.AccessToken);
    Check(payload.Subject == userId.ToString(), "new access token belongs to the user");
    Check(payload.Claims.Any(c => c.Type == AuthClaimNames.SessionId && c.Value == sessionId.ToString()), "session id preserved");
    Check(payload.Claims.Any(c => c.Type == "role" && c.Value == "teacher"), "current role used");

    token = result.RefreshToken;
    var http = new DefaultHttpContext();
    http.Request.Headers.Cookie = $"refresh_token={token}";
    var cookies = new ChunkingCookieManager();
    var controller = new AuthController(null!, null!, null!, sessions, cookies, Options.Create(new AuthCookieOptions())) {
        ControllerContext = new ControllerContext { HttpContext = http },
    };
    var actionResult = await controller.Refresh(default);
    Check(actionResult is OkObjectResult, "refresh endpoint accepts HttpOnly cookie");
    Check(http.Response.Headers.CacheControl == "no-store", "refresh response cannot be cached");
    var actionContext = new ActionContext(http, new RouteData(), new ActionDescriptor());
    var resultContext = new ResultExecutingContext(actionContext, [], actionResult, controller);
    await new AppendLoginCookiesFilter(cookies, Options.Create(new AuthCookieOptions())).OnResultExecutionAsync(resultContext,
        () => Task.FromResult(new ResultExecutedContext(actionContext, [], resultContext.Result, controller)));
    Check(resultContext.Result is OkObjectResult { Value: LoginResponse }, "only public auth response is returned");
    var setCookies = http.Response.Headers.SetCookie.ToString();
    Check(setCookies.Contains("refresh_token=") && setCookies.Contains("access_token="), "both auth cookies renewed");
    Check(setCookies.Contains("httponly") && setCookies.Contains("secure"), "auth cookies remain protected");

    // Ответ контроллера ротировал cookie-токен: дальше работаем с новым значением из Set-Cookie.
    var renewed = System.Text.RegularExpressions.Regex.Match(setCookies, "refresh_token=([^;,]+)").Groups[1].Value;
    Check(renewed.Length > 0 && renewed != token && await IsActive(renewed), "endpoint returns rotated cookie");
    Check(!await IsActive(token), "endpoint revoked the presented token");
    token = renewed;
    http.Request.Headers.Cookie = $"refresh_token={token}";

    // Параллельная ротация одного токена на настоящих блокировках PostgreSQL.
    var raceSession = Guid.NewGuid();
    var raced = await CreateToken(now.AddDays(1), raceSession);
    var bystander = await CreateToken(now.AddDays(1), Guid.NewGuid());
    using var start = new ManualResetEventSlim(false);
    var racers = Enumerable.Range(0, 8).Select(_ => Task.Run(async () => {
        start.Wait();
        return await sessions.Execute(raced, default);
    })).ToArray();
    start.Set();
    var parallel = await Task.WhenAll(racers);
    Check(parallel.Count(x => x is not null) == 1, "concurrent refresh with one token succeeds exactly once");
    Check(await db.QueryFirstOrDefaultAsync<long>(
        "SELECT count(*) FROM refresh_tokens WHERE session_id = @S", new { S = raceSession }, default) == 2,
        "concurrent refresh inserts exactly one replacement");
    // Проигравшие предъявили уже обменянный токен — reuse detection отзывает все токены пользователя.
    Check(await db.QueryFirstOrDefaultAsync<long>(
        "SELECT count(*) FROM refresh_tokens WHERE user_id = @U AND revoked_at_utc IS NULL", new { U = userId }, default) == 0,
        "token reuse during the race revokes all user tokens");
    Check(!await IsActive(bystander) && !await IsActive(token), "reuse revokes other sessions of the user");

    // Повторное предъявление обменянного токена после ротации.
    var victimSession = Guid.NewGuid();
    var stolen = await CreateToken(now.AddDays(1), victimSession);
    var otherDevice = await CreateToken(now.AddDays(1), Guid.NewGuid());
    var otherUserId = Guid.NewGuid();
    await users.CreateUserAsync(new UserModel(otherUserId, new Email("other@example.com"), new FullName("Other User"),
        new PasswordHash("hash"), UserRole.Student, true, false, null, now, now, null, null, null, null, null), default);
    var foreign = await CreateToken(now.AddDays(1), Guid.NewGuid(), otherUserId);
    var legit = await sessions.Execute(stolen, default);
    Check(legit is not null, "first use of a token rotates it");
    Check(await sessions.Execute(stolen, default) is null, "reused token rejected");
    Check(!await IsActive(legit!.RefreshToken) && !await IsActive(otherDevice), "reuse revokes every session of the user");
    Check(await IsActive(foreign), "reuse does not touch other users");
    Check(await sessions.Execute(legit.RefreshToken, default) is null, "replacement of a reused token no longer works");

    // Массовый отзыв с сохранением текущей сессии (смена пароля).
    var keepSession = Guid.NewGuid();
    var kept = await CreateToken(now.AddDays(1), keepSession);
    var dropped = await CreateToken(now.AddDays(1), Guid.NewGuid());
    var revokedCount = await tokens.RevokeAllForUserAsync(userId, now, keepSession, default);
    Check(revokedCount == 1 && await IsActive(kept) && !await IsActive(dropped), "revoke-all keeps only the excepted session");
    Check(await tokens.RevokeAllForUserAsync(userId, now, null, default) == 1 && !await IsActive(kept), "revoke-all without exception");
    Check(await IsActive(foreign), "revoke-all does not touch other users");
    var afterRevoke = await CreateToken(now.AddDays(1), Guid.NewGuid());
    Check(await sessions.Execute(dropped, default) is null && await IsActive(afterRevoke),
        "token revoked by revoke-all is rejected without ending newer sessions");

    // Выход завершает сессию целиком, даже если cookie ещё старая.
    var logoutSession = Guid.NewGuid();
    var beforeRotation = await CreateToken(now.AddDays(1), logoutSession);
    var afterRotation = (await sessions.Execute(beforeRotation, default))!.RefreshToken;
    await sessions.Logout(beforeRotation, default);
    Check(!await IsActive(afterRotation), "logout with an older cookie ends the whole session");
    Check(await IsActive(afterRevoke), "logout does not end other sessions");
    token = afterRevoke;
    http.Request.Headers.Cookie = $"refresh_token={token}";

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
    Check(await db.QueryFirstOrDefaultAsync<long>(
        "SELECT count(*) FROM refresh_tokens WHERE user_id = @U AND revoked_at_utc IS NULL", new { U = userId }, default) == 0,
        "refresh of an inactive user revokes all user tokens");
    var deletedUserToken = await CreateToken(now.AddDays(1), Guid.NewGuid(), otherUserId);
    await users.DeleteUserAsync(otherUserId, default);
    Check(await sessions.Execute(deletedUserToken, default) is null, "deleted user rejected");
    await db.ExecuteAsync("""
        CREATE TABLE notifications (
            id uuid PRIMARY KEY, user_id uuid REFERENCES users(id), calendar_event_id uuid,
            title text NOT NULL, message text NOT NULL, is_read boolean NOT NULL,
            created_at_utc timestamptz NOT NULL);
        """, null, default);
    var notifications = new NotificationRepository(db);
    var otherUser = Guid.NewGuid();
    await users.CreateUserAsync(new UserModel(otherUser, new Email("third@example.com"), new FullName("Other User"),
        new PasswordHash("hash"), UserRole.Student, true, false, null, now, now, null, null, null, null, null), default);
    for (var i = 0; i < 55; i++)
        await notifications.CreateAsync(new NotificationModel(Guid.NewGuid(), userId, null,
            $"Notification {i}", "Message", false, now.AddMinutes(i)), default);
    await notifications.CreateAsync(new NotificationModel(Guid.NewGuid(), otherUser, null,
        "Other user", "Private", false, now.AddDays(1)), default);
    var history = await notifications.GetForUserAsync(userId, 50, default);
    Check(history.Count == 50, "notification history limited to 50");
    Check(history.All(x => x.UserId == userId), "history never contains another user's notifications");
    Check(history.First().Title == "Notification 54" && history.Last().Title == "Notification 5", "newest notifications first");
    await notifications.MarkAllReadAsync(userId, default);
    await notifications.MarkAllReadAsync(userId, default);
    Check((await notifications.GetForUserAsync(userId, 50, default)).All(x => x.IsRead), "mark-all-read is idempotent");
    Check(!(await notifications.GetForUserAsync(otherUser, 50, default)).Single().IsRead,
        "mark-all-read does not modify another user's notifications");
    await AccountEmailChecks.RunAsync(db);
    Console.WriteLine("Passed: token rotation, JWT claims, concurrent refresh, reuse detection, revoke-all, session logout, missing/unknown/expired/revoked tokens, inactive and deleted accounts, notification history/isolation/read status.");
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
