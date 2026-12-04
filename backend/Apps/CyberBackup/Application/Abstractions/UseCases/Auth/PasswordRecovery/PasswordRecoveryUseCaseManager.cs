using Application.Abstractions.Services.Auth;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Mail;
using Application.Abstractions.UseCases.Auth.Contracts;
using Domain.Auth;
using Domain.Mail;
using Domain.Repositories;
using Infrastructure.Exceptions;
using Microsoft.Extensions.Options;

namespace Application.Abstractions.UseCases.Auth.PasswordRecovery;

/// <inheritdoc />
public sealed class PasswordRecoveryUseCaseManager : IPasswordRecoveryUseCaseManager
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    private readonly IUserActionTokenRepository _tokens;
    private readonly IRefreshTokenRepository _refreshTokens;
    private readonly IPasswordHashService _passwordHash;
    private readonly IRequestRateLimiter _limiter;
    private readonly IPasswordAttemptLimiter _attempts;
    private readonly TimeProvider _time;
    private readonly AccountEmailOptions _options;

    public PasswordRecoveryUseCaseManager(
        IUserActionTokenRepository tokens,
        IRefreshTokenRepository refreshTokens,
        IPasswordHashService passwordHash,
        IRequestRateLimiter limiter,
        IPasswordAttemptLimiter attempts,
        TimeProvider time,
        IOptions<AccountEmailOptions> options)
    {
        _tokens = tokens;
        _refreshTokens = refreshTokens;
        _passwordHash = passwordHash;
        _limiter = limiter;
        _attempts = attempts;
        _time = time;
        _options = options.Value;
    }

    /// <inheritdoc />
    public async Task RequestAsync(string email, string? clientIp, CancellationToken cancellationToken)
    {
        var normalized = email.Trim().ToLowerInvariant();

        await _limiter.EnsureAllowedAsync($"password-reset:ip:{clientIp}", _options.PasswordResetRequestsPerIpPerHour,
            Hour, cancellationToken);
        await _limiter.EnsureAllowedAsync($"password-reset:email:{normalized}",
            _options.PasswordResetRequestsPerAddressPerHour, Hour, cancellationToken);

        // Токен и письмо готовятся для любого адреса, а запись в базу — один оператор, который для неизвестного
        // адреса просто ничего не вставляет: ответ и его время не выдают, есть ли учётная запись
        var now = _time.GetUtcNow();
        var lifetime = TimeSpan.FromMinutes(_options.PasswordResetLifetimeMinutes);
        var (token, hash) = AccountTokens.Create();
        var mail = AccountEmailTemplates.PasswordReset(AccountLinks.ResetPassword(_options, token), lifetime);

        await _tokens.IssuePasswordResetAsync(
            normalized,
            new NewUserToken(UUIDNext.Uuid.NewSequential(), hash, now, now + lifetime),
            new OutboxEmail(UUIDNext.Uuid.NewSequential(), AccountEmailTemplates.PasswordResetKind,
                mail.Subject, mail.HtmlBody, mail.TextBody, now, now + lifetime),
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<UserTokenLookup> ValidateAsync(string? token, string? clientIp, CancellationToken cancellationToken)
    {
        await _limiter.EnsureAllowedAsync($"account-link:ip:{clientIp}", _options.LinkChecksPerIpPerHour, Hour,
            cancellationToken);

        return AccountTokens.IsWellFormed(token)
            ? await _tokens.FindAsync(UserTokenPurpose.PasswordReset, AccountTokens.Hash(token!), _time.GetUtcNow(),
                cancellationToken)
            : UserTokenLookup.Invalid;
    }

    /// <inheritdoc />
    public async Task ResetAsync(string? token, string newPassword, string? clientIp, CancellationToken cancellationToken)
    {
        if (!PasswordPolicy.IsSatisfiedBy(newPassword))
        {
            throw new BusinessException(ErrorCodes.PasswordInvalid,
                $"Пароль должен содержать от {PasswordPolicy.MinLength} до {PasswordPolicy.MaxLength} символов");
        }

        // Дешёвая проверка ссылки до bcrypt: перебор ссылок не нагружает процессор
        var lookup = await ValidateAsync(token, clientIp, cancellationToken);
        if (lookup.Status != UserTokenStatus.Valid)
        {
            throw AccountLinkErrors.For(lookup.Status);
        }

        var hash = AccountTokens.Hash(token!);
        var passwordHash = _passwordHash.Hash(newPassword);
        var now = _time.GetUtcNow();

        var reset = await _tokens.ResetPasswordAsync(hash, passwordHash, now, cancellationToken);
        if (reset is null)
        {
            // Ссылку успели использовать параллельно или она истекла за время хэширования
            var current = await _tokens.FindAsync(UserTokenPurpose.PasswordReset, hash, _time.GetUtcNow(), cancellationToken);
            throw AccountLinkErrors.For(current.Status == UserTokenStatus.Valid ? UserTokenStatus.Used : current.Status);
        }

        // Пароль мог знать посторонний: завершаем все сессии, включая текущую
        await _refreshTokens.RevokeAllForUserAsync(reset.UserId, now, null, cancellationToken);

        // Владение почтой доказано: блокировка входа и смены пароля, наработанная перебором, больше не нужна
        await _attempts.ResetAsync(PasswordAttemptKeys.Login(reset.Email), cancellationToken);
        await _attempts.ResetAsync(PasswordAttemptKeys.PasswordChange(reset.UserId), cancellationToken);
    }
}
