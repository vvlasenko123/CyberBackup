using Application.Abstractions.Services.Auth;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.UseCases.Auth.Contracts;
using Domain.Auth;
using Domain.Repositories;
using Infrastructure.Exceptions;
using Microsoft.Extensions.Options;

namespace Application.Abstractions.UseCases.Auth.PasswordRecovery;

/// <inheritdoc />
public sealed class EmailConfirmationUseCaseManager : IEmailConfirmationUseCaseManager
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    private readonly IUserActionTokenRepository _tokens;
    private readonly IEmailConfirmationService _confirmation;
    private readonly IRequestRateLimiter _limiter;
    private readonly IJwtService _jwt;
    private readonly TimeProvider _time;
    private readonly AccountEmailOptions _options;

    public EmailConfirmationUseCaseManager(
        IUserActionTokenRepository tokens,
        IEmailConfirmationService confirmation,
        IRequestRateLimiter limiter,
        IJwtService jwt,
        TimeProvider time,
        IOptions<AccountEmailOptions> options)
    {
        _tokens = tokens;
        _confirmation = confirmation;
        _limiter = limiter;
        _jwt = jwt;
        _time = time;
        _options = options.Value;
    }

    /// <inheritdoc />
    public async Task ConfirmAsync(string? token, string? clientIp, CancellationToken cancellationToken)
    {
        await _limiter.EnsureAllowedAsync($"account-link:ip:{clientIp}", _options.LinkChecksPerIpPerHour, Hour,
            cancellationToken);

        if (!AccountTokens.IsWellFormed(token))
        {
            throw AccountLinkErrors.For(UserTokenStatus.Invalid);
        }

        var hash = AccountTokens.Hash(token!);
        if (await _tokens.ConfirmEmailAsync(hash, _time.GetUtcNow(), cancellationToken) is not null)
        {
            return;
        }

        var lookup = await _tokens.FindAsync(UserTokenPurpose.EmailConfirmation, hash, _time.GetUtcNow(), cancellationToken);
        throw AccountLinkErrors.For(lookup.Status == UserTokenStatus.Valid ? UserTokenStatus.Used : lookup.Status);
    }

    /// <inheritdoc />
    public async Task ResendAsync(CancellationToken cancellationToken)
    {
        var user = _jwt.GetCurrentUser();

        await _limiter.EnsureAllowedAsync($"email-confirmation:user:{user.UserId}",
            _options.ConfirmationResendsPerUserPerHour, Hour, cancellationToken);

        if (!await _confirmation.SendAsync(user.UserId, cancellationToken))
        {
            throw new BusinessException(ErrorCodes.AuthEmailAlreadyConfirmed, "Адрес уже подтверждён");
        }
    }
}
