using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.UseCases.Auth.Contracts;
using Application.DTO.Auth;
using Domain.Repositories;

namespace Application.Abstractions.UseCases.Auth;

/// <summary>Продлевает сессию через refresh token, проверяя актуальное состояние пользователя.</summary>
public sealed class RefreshSessionUseCaseManager(
    IRefreshTokenRepository tokens,
    IUserRepository users,
    IRefreshTokenService refreshTokens,
    IJwtService jwt,
    IAuthTokenDefaultsService defaults) : IRefreshSessionUseCaseManager
{
    public async Task<LoginResultDto?> Execute(string refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) return null;

        var nowUtc = DateTimeOffset.UtcNow;
        var expiresAt = refreshTokens.GetExpiresAtUtc(nowUtc);
        var session = await tokens.ExtendAsync(refreshTokens.Hash(refreshToken), nowUtc, expiresAt, cancellationToken);
        if (session is null) return null;

        var user = await users.GetByIdAsync(session.UserId, cancellationToken);
        if (user is null || !user.IsActive) return null;

        var accessToken = jwt.GenerateAccessToken(new TokenUserDataDto(
            user.Id, defaults.ClientId, session.SessionId, defaults.Scopes,
            Array.AsReadOnly([user.Role.ToString()])));

        return new LoginResultDto(user.Id, accessToken.AccessToken, refreshToken,
            accessToken.ExpiresAtUtc, expiresAt, user.MustChangePassword);
    }

    public Task Logout(string refreshToken, CancellationToken cancellationToken) =>
        string.IsNullOrWhiteSpace(refreshToken) ? Task.CompletedTask :
            tokens.RevokeAsync(refreshTokens.Hash(refreshToken), DateTimeOffset.UtcNow, cancellationToken);
}
