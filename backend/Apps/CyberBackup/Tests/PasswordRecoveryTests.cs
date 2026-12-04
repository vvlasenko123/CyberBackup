using Application.Abstractions.Services.Auth;
using Application.Abstractions.Services.Mail;
using Application.Abstractions.Services.User;
using Application.Abstractions.UseCases.Auth.PasswordRecovery;
using Application.DTO.User;
using Domain.Auth;
using Domain.User.Enums;
using Infrastructure.Exceptions;
using Microsoft.Extensions.Options;
using Tests.Support;
using Xunit;

namespace Tests;

/// <summary>
/// Токены из писем, лимиты, восстановление пароля и подтверждение адреса (CB-20)
/// </summary>
public sealed class PasswordRecoveryTests
{
    private readonly InMemoryAccountStore _store = new();
    private readonly InMemoryRefreshTokenRepository _refresh = new();
    private readonly TestClock _clock = new();
    private readonly AccountEmailOptions _options = new() { PublicAppUrl = "https://neolab.example.ru/" };
    private readonly StubJwtService _jwt = new();
    private readonly InMemoryLoginAttemptRepository _attempts = new();

    private PasswordAttemptLimiter Attempts() => new(_attempts, _clock, PasswordAttemptPolicy.Default);

    private PasswordRecoveryUseCaseManager Recovery() => new(_store, _refresh, new CountingPasswordHashService(),
        new RequestRateLimiter(_store, _clock), Attempts(), _clock, Options.Create(_options));

    private EmailConfirmationService Confirmation() => new(_store, _clock, Options.Create(_options),
        new ListLogger<EmailConfirmationService>());

    private EmailConfirmationUseCaseManager ConfirmationUseCase() => new(_store, Confirmation(),
        new RequestRateLimiter(_store, _clock), _jwt, _clock, Options.Create(_options));

    private static string TokenFrom(InMemoryAccountStore.MailRow mail)
    {
        const string marker = "#token=";
        var start = mail.TextBody.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        return mail.TextBody.Substring(start, AccountTokens.TokenLength);
    }

    [Fact]
    public void Tokens_are_256_bit_base64url_and_stored_only_as_sha256()
    {
        var tokens = Enumerable.Range(0, 200).Select(_ => AccountTokens.Create()).ToList();

        Assert.All(tokens, x =>
        {
            Assert.Equal(AccountTokens.TokenLength, x.Token.Length);
            Assert.True(AccountTokens.IsWellFormed(x.Token));
            Assert.Matches("^[0-9a-f]{64}$", x.Hash);
            Assert.Equal(AccountTokens.Hash(x.Token), x.Hash);
            Assert.DoesNotContain(x.Token, x.Hash);
        });
        Assert.Equal(tokens.Count, tokens.Select(x => x.Token).Distinct().Count());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA'")]
    public void Malformed_tokens_are_rejected_without_database(string? token)
    {
        Assert.False(AccountTokens.IsWellFormed(token));
    }

    [Fact]
    public async Task Request_for_existing_account_queues_one_email_with_link_from_public_url()
    {
        _store.AddUser("student@urfu.ru");

        await Recovery().RequestAsync("  Student@URFU.ru ", "10.0.0.1", default);

        var mail = Assert.Single(_store.Outbox);
        Assert.Equal("student@urfu.ru", mail.Recipient);
        Assert.Equal(AccountEmailTemplates.PasswordResetKind, mail.Kind);
        Assert.Equal(_clock.GetUtcNow().AddMinutes(30), mail.ExpiresAtUtc);
        Assert.Contains("https://neolab.example.ru/reset-password#token=", mail.TextBody);
        Assert.Contains("Ссылка действует 30 минут с момента запроса.", mail.TextBody);

        var token = TokenFrom(mail);
        var stored = Assert.Single(_store.Tokens);
        Assert.Equal(AccountTokens.Hash(token), stored.Hash);
        Assert.NotEqual(token, stored.Hash);
    }

    [Fact]
    public async Task Request_for_unknown_inactive_or_unconfirmed_address_is_silent()
    {
        _store.AddUser("blocked@urfu.ru").IsActive = false;
        _store.AddUser("new@urfu.ru").EmailConfirmedAtUtc = null;
        var recovery = Recovery();

        await recovery.RequestAsync("nobody@urfu.ru", "10.0.0.1", default);
        await recovery.RequestAsync("blocked@urfu.ru", "10.0.0.1", default);
        await recovery.RequestAsync("new@urfu.ru", "10.0.0.1", default);

        Assert.Empty(_store.Outbox);
        Assert.Empty(_store.Tokens);
    }

    [Fact]
    public async Task Fourth_request_per_address_within_an_hour_is_limited_for_any_address()
    {
        _store.AddUser("student@urfu.ru");
        var recovery = Recovery();

        foreach (var email in new[] { "student@urfu.ru", "nobody@urfu.ru" })
        {
            for (var i = 0; i < 3; i++)
            {
                await recovery.RequestAsync(email, $"10.0.0.{i}", default);
            }

            var limited = await Assert.ThrowsAsync<RequestRateLimitedException>(() =>
                recovery.RequestAsync(email.ToUpperInvariant(), "10.0.1.1", default));
            Assert.InRange(limited.RetryAfterSeconds, 1, 3600);
        }

        Assert.Equal(3, _store.Outbox.Count);
        _clock.Advance(TimeSpan.FromHours(1));
        await recovery.RequestAsync("student@urfu.ru", "10.0.0.9", default);
        Assert.Equal(4, _store.Outbox.Count);
    }

    [Fact]
    public async Task Requests_from_one_IP_are_limited_across_addresses()
    {
        var recovery = Recovery();
        for (var i = 0; i < _options.PasswordResetRequestsPerIpPerHour; i++)
        {
            await recovery.RequestAsync($"user{i}@urfu.ru", "10.9.9.9", default);
        }

        await Assert.ThrowsAsync<RequestRateLimitedException>(() =>
            recovery.RequestAsync("another@urfu.ru", "10.9.9.9", default));
        await recovery.RequestAsync("another@urfu.ru", "10.9.9.10", default);
    }

    [Fact]
    public async Task New_request_supersedes_previous_link()
    {
        _store.AddUser("student@urfu.ru");
        var recovery = Recovery();
        await recovery.RequestAsync("student@urfu.ru", "10.0.0.1", default);
        await recovery.RequestAsync("student@urfu.ru", "10.0.0.1", default);
        var first = TokenFrom(_store.Outbox[0]);
        var second = TokenFrom(_store.Outbox[1]);

        Assert.Equal(UserTokenStatus.Used, (await recovery.ValidateAsync(first, "10.0.0.1", default)).Status);
        Assert.Equal(UserTokenStatus.Valid, (await recovery.ValidateAsync(second, "10.0.0.1", default)).Status);
    }

    [Fact]
    public async Task Reset_changes_password_once_and_revokes_every_session()
    {
        var user = _store.AddUser("student@urfu.ru");
        _refresh.Add(user.Id, "session-a", Guid.NewGuid(), _clock.GetUtcNow().AddDays(7));
        _refresh.Add(user.Id, "session-b", Guid.NewGuid(), _clock.GetUtcNow().AddDays(7));
        var recovery = Recovery();
        await recovery.RequestAsync("student@urfu.ru", "10.0.0.1", default);
        var token = TokenFrom(_store.Outbox.Single());

        var lookup = await recovery.ValidateAsync(token, "10.0.0.1", default);
        Assert.Equal(UserTokenStatus.Valid, lookup.Status);
        Assert.Equal(_clock.GetUtcNow().AddMinutes(30), lookup.ExpiresAtUtc);

        await recovery.ResetAsync(token, "new-password-1", "10.0.0.1", default);

        Assert.Equal("hash:new-password-1", user.PasswordHash);
        Assert.False(user.MustChangePassword);
        Assert.Contains((user.Id, (Guid?)null), _refresh.RevokeAllCalls);
        Assert.False(_refresh.IsActive("session-a", _clock.GetUtcNow()));
        Assert.False(_refresh.IsActive("session-b", _clock.GetUtcNow()));

        var reused = await Assert.ThrowsAsync<BusinessException>(() =>
            recovery.ResetAsync(token, "other-password-2", "10.0.0.1", default));
        Assert.Equal(ErrorCodes.AuthLinkUsed, reused.Code);
        Assert.Equal("hash:new-password-1", user.PasswordHash);
    }

    [Fact]
    public async Task Reset_by_link_clears_login_lockout_and_password_change_counter()
    {
        // Владелец, забывший пароль, после серии неверных попыток сбрасывает его по ссылке
        // и должен сразу войти, а не ждать конца блокировки, наработанной в том числе посторонним
        var user = _store.AddUser("student@urfu.ru");
        var limiter = Attempts();
        for (var i = 0; i < PasswordAttemptPolicy.Default.MaxAttempts; i++)
        {
            await limiter.BeginAttemptAsync(PasswordAttemptKeys.Login("Student@URFU.ru"), default);
            await limiter.BeginAttemptAsync(PasswordAttemptKeys.PasswordChange(user.Id), default);
        }
        var other = _store.AddUser("other@urfu.ru");
        await limiter.BeginAttemptAsync(PasswordAttemptKeys.Login("other@urfu.ru"), default);
        Assert.False((await limiter.BeginAttemptAsync(PasswordAttemptKeys.Login("student@urfu.ru"), default)).IsAllowed);
        Assert.Equal(3, _attempts.Keys.Count);

        var recovery = Recovery();
        await recovery.RequestAsync("student@urfu.ru", "10.0.0.1", default);
        await recovery.ResetAsync(TokenFrom(_store.Outbox.Single()), "new-password-1", "10.0.0.1", default);

        var login = await limiter.BeginAttemptAsync(PasswordAttemptKeys.Login("student@urfu.ru"), default);
        Assert.True(login.IsAllowed);
        Assert.Equal(PasswordAttemptPolicy.Default.MaxAttempts - 1, login.RemainingAttempts);
        Assert.True((await limiter.BeginAttemptAsync(PasswordAttemptKeys.PasswordChange(user.Id), default)).IsAllowed);
        // Счётчик другого пользователя не тронут
        Assert.Equal(PasswordAttemptPolicy.Default.MaxAttempts - 2,
            (await limiter.BeginAttemptAsync(PasswordAttemptKeys.Login("other@urfu.ru"), default)).RemainingAttempts);
        Assert.NotEqual(user.Id, other.Id);
    }

    [Fact]
    public async Task Failed_reset_keeps_login_lockout()
    {
        _store.AddUser("student@urfu.ru");
        var limiter = Attempts();
        for (var i = 0; i < PasswordAttemptPolicy.Default.MaxAttempts; i++)
        {
            await limiter.BeginAttemptAsync(PasswordAttemptKeys.Login("student@urfu.ru"), default);
        }

        await Assert.ThrowsAsync<BusinessException>(() =>
            Recovery().ResetAsync(AccountTokens.Create().Token, "new-password-1", "10.0.0.1", default));

        Assert.False((await limiter.BeginAttemptAsync(PasswordAttemptKeys.Login("student@urfu.ru"), default)).IsAllowed);
    }

    [Fact]
    public async Task Expired_and_foreign_links_are_rejected()
    {
        _store.AddUser("student@urfu.ru");
        var recovery = Recovery();
        await recovery.RequestAsync("student@urfu.ru", "10.0.0.1", default);
        var token = TokenFrom(_store.Outbox.Single());
        _clock.Advance(TimeSpan.FromMinutes(30));

        Assert.Equal(UserTokenStatus.Expired, (await recovery.ValidateAsync(token, "10.0.0.1", default)).Status);
        var expired = await Assert.ThrowsAsync<BusinessException>(() =>
            recovery.ResetAsync(token, "new-password-1", "10.0.0.1", default));
        Assert.Equal(ErrorCodes.AuthLinkExpired, expired.Code);

        var unknown = await Assert.ThrowsAsync<BusinessException>(() =>
            recovery.ResetAsync(AccountTokens.Create().Token, "new-password-1", "10.0.0.1", default));
        Assert.Equal(ErrorCodes.AuthLinkInvalid, unknown.Code);
    }

    [Fact]
    public async Task Confirmation_link_cannot_reset_password()
    {
        var user = _store.AddUser("new@urfu.ru");
        user.EmailConfirmedAtUtc = null;
        await Confirmation().SendAsync(user.Id, default);
        var token = TokenFrom(_store.Outbox.Single());

        var error = await Assert.ThrowsAsync<BusinessException>(() =>
            Recovery().ResetAsync(token, "new-password-1", "10.0.0.1", default));
        Assert.Equal(ErrorCodes.AuthLinkInvalid, error.Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1234567")]
    [InlineData("        ")]
    public async Task Weak_password_is_rejected_before_the_link_is_used(string password)
    {
        _store.AddUser("student@urfu.ru");
        var recovery = Recovery();
        await recovery.RequestAsync("student@urfu.ru", "10.0.0.1", default);
        var token = TokenFrom(_store.Outbox.Single());

        var error = await Assert.ThrowsAsync<BusinessException>(() => recovery.ResetAsync(token, password, "10.0.0.1", default));

        Assert.Equal(ErrorCodes.PasswordInvalid, error.Code);
        Assert.Equal(UserTokenStatus.Valid, (await recovery.ValidateAsync(token, "10.0.0.1", default)).Status);
    }

    [Fact]
    public async Task Parallel_resets_with_one_link_succeed_once()
    {
        var user = _store.AddUser("student@urfu.ru");
        var recovery = Recovery();
        await recovery.RequestAsync("student@urfu.ru", "10.0.0.1", default);
        var token = TokenFrom(_store.Outbox.Single());

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(async () =>
        {
            try
            {
                await recovery.ResetAsync(token, $"parallel-password-{i}", "10.0.0.1", default);
                return true;
            }
            catch (BusinessException)
            {
                return false;
            }
        })));

        Assert.Equal(1, results.Count(x => x));
        Assert.StartsWith("hash:parallel-password-", user.PasswordHash);
    }

    [Fact]
    public async Task Email_confirmation_marks_address_once_and_old_links_stop_working()
    {
        var user = _store.AddUser("new@urfu.ru");
        user.EmailConfirmedAtUtc = null;
        var service = Confirmation();
        Assert.True(await service.SendAsync(user.Id, default));
        Assert.True(await service.SendAsync(user.Id, default));
        var first = TokenFrom(_store.Outbox[0]);
        var second = TokenFrom(_store.Outbox[1]);
        Assert.Contains("https://neolab.example.ru/confirm-email#token=", _store.Outbox[1].TextBody);
        Assert.Contains("48 часов", _store.Outbox[1].TextBody);

        var superseded = await Assert.ThrowsAsync<BusinessException>(() => ConfirmationUseCase().ConfirmAsync(first, "10.0.0.1", default));
        Assert.Equal(ErrorCodes.AuthLinkUsed, superseded.Code);

        await ConfirmationUseCase().ConfirmAsync(second, "10.0.0.1", default);
        Assert.Equal(_clock.GetUtcNow(), user.EmailConfirmedAtUtc);

        var reused = await Assert.ThrowsAsync<BusinessException>(() => ConfirmationUseCase().ConfirmAsync(second, "10.0.0.1", default));
        Assert.Equal(ErrorCodes.AuthLinkUsed, reused.Code);
        Assert.False(await service.SendAsync(user.Id, default));
    }

    [Fact]
    public async Task Expired_confirmation_link_is_rejected()
    {
        var user = _store.AddUser("new@urfu.ru");
        user.EmailConfirmedAtUtc = null;
        await Confirmation().SendAsync(user.Id, default);
        var token = TokenFrom(_store.Outbox.Single());
        _clock.Advance(TimeSpan.FromHours(48));

        var error = await Assert.ThrowsAsync<BusinessException>(() => ConfirmationUseCase().ConfirmAsync(token, "10.0.0.1", default));
        Assert.Equal(ErrorCodes.AuthLinkExpired, error.Code);
        Assert.Null(user.EmailConfirmedAtUtc);
    }

    [Fact]
    public async Task Resend_is_limited_and_reports_already_confirmed_address()
    {
        var user = _store.AddUser("new@urfu.ru");
        user.EmailConfirmedAtUtc = null;
        _jwt.CurrentUserId = user.Id;
        var useCase = ConfirmationUseCase();

        for (var i = 0; i < 3; i++)
        {
            await useCase.ResendAsync(default);
        }

        await Assert.ThrowsAsync<RequestRateLimitedException>(() => useCase.ResendAsync(default));
        Assert.Equal(3, _store.Outbox.Count);

        _clock.Advance(TimeSpan.FromHours(1));
        user.EmailConfirmedAtUtc = _clock.GetUtcNow();
        var confirmed = await Assert.ThrowsAsync<BusinessException>(() => useCase.ResendAsync(default));
        Assert.Equal(ErrorCodes.AuthEmailAlreadyConfirmed, confirmed.Code);
    }

    [Fact]
    public async Task Admin_email_change_requests_confirmation_of_new_address()
    {
        var users = new CredentialsUserRepository();
        var user = users.Add("old@urfu.ru", "hash:x");
        var confirmation = new RecordingEmailConfirmationService();
        var service = new UpdateUserService(users, new CountingPasswordHashService(), _refresh, confirmation);

        await service.Update(new UpdateUserDto
        {
            Id = user.Id, Email = "OLD@urfu.ru", FullName = user.FullName.Value, Role = UserRole.Student, IsActive = true,
        }, default);
        Assert.Empty(confirmation.Requested);

        await service.Update(new UpdateUserDto
        {
            Id = user.Id, Email = "new@urfu.ru", FullName = user.FullName.Value, Role = UserRole.Student, IsActive = true,
        }, default);
        Assert.Equal([user.Id], confirmation.Requested);
    }
}
