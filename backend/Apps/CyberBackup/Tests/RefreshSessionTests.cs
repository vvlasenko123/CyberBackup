using Application.Abstractions.Services.User;
using Application.Abstractions.UseCases.Auth;
using Application.Abstractions.UseCases.User;
using Application.DTO.Auth;
using Application.DTO.User;
using Application.Abstractions.Services.Auth;
using Domain.User;
using Domain.User.Enums;
using Infrastructure.Auth.Options;
using Infrastructure.Auth.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tests.Support;
using Xunit;

namespace Tests;

/// <summary>
/// Ротация refresh-токена, reuse detection и массовый отзыв сессий (CB-6)
/// </summary>
public sealed class RefreshSessionTests
{
    private readonly InMemoryRefreshTokenRepository _tokens = new();
    private readonly CredentialsUserRepository _users = new();
    private readonly RefreshTokenService _refresh = new(Options.Create(new RefreshTokenOptions()));
    private readonly ListLogger<RefreshSessionUseCaseManager> _logger = new();
    private readonly StubJwtService _jwt = new();
    private readonly UserModel _user;
    private readonly UserModel _otherUser;

    public RefreshSessionTests()
    {
        _user = _users.Add("user@example.com", "hash:old-password");
        _otherUser = _users.Add("other@example.com", "hash:x");
        _tokens.IsUserActive = id => _users.Find(id)?.IsActive ?? false;
    }

    private RefreshSessionUseCaseManager Sessions() =>
        new(_tokens, _users, _refresh, _jwt, new StubAuthTokenDefaults(), _logger);

    private string Issue(UserModel user, Guid? sessionId = null, DateTimeOffset? expiresAt = null)
    {
        var token = _refresh.GenerateRefreshToken(DateTimeOffset.UtcNow);
        _tokens.Add(user.Id, token.RefreshTokenHash, sessionId ?? Guid.NewGuid(),
            expiresAt ?? DateTimeOffset.UtcNow.AddDays(7));
        return token.RefreshToken;
    }

    private ChangePasswordUseCaseManager PasswordChange() => new(_users, _jwt, new CountingPasswordHashService(),
        new PasswordAttemptLimiter(new InMemoryLoginAttemptRepository(), new ManualTimeProvider(),
            PasswordAttemptPolicy.Default), _tokens);

    private bool Active(string token) => _tokens.IsActive(_refresh.Hash(token), DateTimeOffset.UtcNow);

    [Fact]
    public async Task Refresh_rotates_token_and_keeps_session()
    {
        var sessionId = Guid.NewGuid();
        var old = Issue(_user, sessionId);

        var result = await Sessions().Execute(old, CancellationToken.None);

        Assert.NotNull(result);
        Assert.NotEqual(old, result.RefreshToken);
        Assert.False(Active(old));
        Assert.True(Active(result.RefreshToken));
        Assert.True(result.RefreshTokenExpiresAtUtc > DateTimeOffset.UtcNow.AddDays(6));
        var rows = _tokens.Rows;
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.Equal(sessionId, row.SessionId));
        Assert.Equal(rows[1].Id, rows[0].ReplacedBy);
        Assert.DoesNotContain(rows, row => row.Hash == old || row.Hash == result.RefreshToken);
    }

    [Fact]
    public async Task Rotated_chain_keeps_working()
    {
        var token = Issue(_user);
        for (var i = 0; i < 3; i++)
        {
            var result = await Sessions().Execute(token, CancellationToken.None);
            Assert.NotNull(result);
            token = result.RefreshToken;
        }

        Assert.True(Active(token));
        Assert.Empty(_tokens.RevokeAllCalls);
    }

    [Fact]
    public async Task Reusing_a_rotated_token_revokes_every_session_of_the_user_only()
    {
        var stolen = Issue(_user);
        var otherDevice = Issue(_user);
        var otherUser = Issue(_otherUser);
        var rotated = await Sessions().Execute(stolen, CancellationToken.None);

        var reused = await Sessions().Execute(stolen, CancellationToken.None);

        Assert.Null(reused);
        Assert.False(Active(rotated!.RefreshToken));
        Assert.False(Active(otherDevice));
        Assert.True(Active(otherUser));
        Assert.Null(await Sessions().Execute(rotated.RefreshToken, CancellationToken.None));
        var warning = Assert.Single(_logger.Entries, e => e.Level == LogLevel.Warning);
        Assert.DoesNotContain(stolen, warning.Message);
        Assert.DoesNotContain(_refresh.Hash(stolen), warning.Message);
    }

    [Fact]
    public async Task Concurrent_refresh_with_one_token_succeeds_once()
    {
        var token = Issue(_user);

        var results = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => Sessions().Execute(token, CancellationToken.None))));

        Assert.Single(results, r => r is not null);
        // Проигравшие запросы предъявили уже обменянный токен: это неотличимо от кражи
        Assert.DoesNotContain(_tokens.Rows, row => row.RevokedAtUtc is null);
    }

    [Fact]
    public async Task Logged_out_token_is_rejected_without_revoking_other_sessions()
    {
        var loggedOut = Issue(_user);
        var otherDevice = Issue(_user);
        await Sessions().Logout(loggedOut, CancellationToken.None);

        Assert.Null(await Sessions().Execute(loggedOut, CancellationToken.None));
        Assert.True(Active(otherDevice));
        Assert.Empty(_tokens.RevokeAllCalls);
    }

    [Fact]
    public async Task Logout_ends_the_whole_session_including_older_and_newer_tokens()
    {
        var sessionId = Guid.NewGuid();
        var first = Issue(_user, sessionId);
        var otherDevice = Issue(_user);
        var second = (await Sessions().Execute(first, CancellationToken.None))!.RefreshToken;

        // Клиент мог отправить выход со старой cookie, пока обновление ещё летело
        await Sessions().Logout(first, CancellationToken.None);

        Assert.False(Active(second));
        Assert.True(Active(otherDevice));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("unknown")]
    public async Task Missing_or_unknown_token_is_rejected(string token)
    {
        Assert.Null(await Sessions().Execute(token, CancellationToken.None));
        Assert.Empty(_tokens.RevokeAllCalls);
    }

    [Fact]
    public async Task Expired_token_is_rejected_without_mass_revocation()
    {
        var expired = Issue(_user, expiresAt: DateTimeOffset.UtcNow.AddSeconds(-1));
        var otherDevice = Issue(_user);

        Assert.Null(await Sessions().Execute(expired, CancellationToken.None));
        Assert.True(Active(otherDevice));
    }

    [Fact]
    public async Task Deactivated_account_cannot_refresh_and_loses_all_sessions()
    {
        var token = Issue(_user);
        var otherDevice = Issue(_user);
        Deactivate(_user);

        Assert.Null(await Sessions().Execute(token, CancellationToken.None));
        Assert.False(Active(token));
        Assert.False(Active(otherDevice));
    }

    [Fact]
    public async Task Account_removed_after_rotation_check_is_rejected_and_revoked()
    {
        var token = Issue(_user);
        // users.is_active ещё true в SQL, но пользователя уже нет при чтении
        _tokens.IsUserActive = _ => true;
        _users.Remove(_user.Id);

        Assert.Null(await Sessions().Execute(token, CancellationToken.None));
        Assert.DoesNotContain(_tokens.Rows, row => row.RevokedAtUtc is null);
    }

    [Fact]
    public async Task Password_change_revokes_other_sessions_and_keeps_current_one()
    {
        var currentSession = Guid.NewGuid();
        var current = Issue(_user, currentSession);
        var otherDevice = Issue(_user);
        var otherUser = Issue(_otherUser);
        _jwt.CurrentUserId = _user.Id;
        _jwt.CurrentSessionId = currentSession;
        var manager = PasswordChange();

        await manager.Execute(new ChangePasswordDto { CurrentPassword = "old-password", NewPassword = "new-password" },
            CancellationToken.None);

        Assert.True(Active(current));
        Assert.False(Active(otherDevice));
        Assert.True(Active(otherUser));
    }

    [Fact]
    public async Task Password_change_without_session_claim_revokes_all_sessions()
    {
        var token = Issue(_user);
        _jwt.CurrentUserId = _user.Id;
        var manager = PasswordChange();

        await manager.Execute(new ChangePasswordDto { CurrentPassword = "old-password", NewPassword = "new-password" },
            CancellationToken.None);

        Assert.False(Active(token));
    }

    [Fact]
    public async Task Wrong_current_password_keeps_sessions()
    {
        var token = Issue(_user);
        _jwt.CurrentUserId = _user.Id;
        var manager = PasswordChange();

        await Assert.ThrowsAsync<InvalidPasswordAttemptException>(() => manager.Execute(
            new ChangePasswordDto { CurrentPassword = "wrong", NewPassword = "new-password" }, CancellationToken.None));

        Assert.True(Active(token));
    }

    [Theory]
    [InlineData(false, null, true)]
    [InlineData(true, "reset-password", true)]
    [InlineData(true, null, false)]
    [InlineData(true, "  ", false)]
    public async Task Admin_update_revokes_sessions_on_block_or_password_reset(bool isActive, string? password, bool revoked)
    {
        var token = Issue(_user);
        var otherUser = Issue(_otherUser);
        var service = new UpdateUserService(_users, new CountingPasswordHashService(), _tokens, new RecordingEmailConfirmationService());

        await service.Update(new UpdateUserDto
        {
            Id = _user.Id, Email = _user.Email.Value, FullName = _user.FullName.Value, Password = password,
            Role = UserRole.Teacher, IsActive = isActive,
        }, CancellationToken.None);

        Assert.Equal(!revoked, Active(token));
        Assert.True(Active(otherUser));
    }

    private void Deactivate(UserModel user) => _users.UpdateUserAsync(new UserModel(user.Id, user.Email, user.FullName,
        user.Password, user.Role, false, user.MustChangePassword, user.CreatedBy, user.CreatedAt, user.UpdatedAt,
        user.AvatarPath, user.AvatarUpdatedAt, user.Phone, user.Telegram, user.Vk), CancellationToken.None);
}
