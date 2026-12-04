using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.UseCases.Auth.Contracts;
using Application.DTO.Auth;
using Domain.Repositories;
using Microsoft.Extensions.Logging;

namespace Application.Abstractions.UseCases.Auth;

/// <summary>
/// Продлевает сессию через refresh token: каждый успешный вызов выдаёт новый refresh token,
/// а повторное предъявление уже обменянного токена отзывает все сессии пользователя.
/// </summary>
public sealed class RefreshSessionUseCaseManager(
    IRefreshTokenRepository tokens,
    IUserRepository users,
    IRefreshTokenService refreshTokens,
    IJwtService jwt,
    IAuthTokenDefaultsService defaults,
    ILogger<RefreshSessionUseCaseManager> logger) : IRefreshSessionUseCaseManager
{
    public async Task<LoginResultDto?> Execute(string refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) return null;

        var nowUtc = DateTimeOffset.UtcNow;
        var presentedHash = refreshTokens.Hash(refreshToken);
        var next = refreshTokens.GenerateRefreshToken(nowUtc);
        var session = await tokens.RotateAsync(presentedHash, UUIDNext.Uuid.NewSequential(),
            next.RefreshTokenHash, nowUtc, next.ExpiresAtUtc, cancellationToken);
        if (session is null)
        {
            await RejectAsync(presentedHash, nowUtc, cancellationToken);
            return null;
        }

        var user = await users.GetByIdAsync(session.UserId, cancellationToken);
        if (user is null || !user.IsActive)
        {
            // Аккаунт отключили между проверкой в SQL и чтением пользователя.
            await tokens.RevokeAllForUserAsync(session.UserId, nowUtc, null, cancellationToken);
            return null;
        }

        var accessToken = jwt.GenerateAccessToken(new TokenUserDataDto(
            user.Id, defaults.ClientId, session.SessionId, defaults.Scopes,
            Array.AsReadOnly([user.Role.ToString()])));

        return new LoginResultDto(user.Id, accessToken.AccessToken, next.RefreshToken,
            accessToken.ExpiresAtUtc, next.ExpiresAtUtc, user.MustChangePassword);
    }

    public Task Logout(string refreshToken, CancellationToken cancellationToken) =>
        string.IsNullOrWhiteSpace(refreshToken) ? Task.CompletedTask :
            tokens.RevokeSessionAsync(refreshTokens.Hash(refreshToken), DateTimeOffset.UtcNow, cancellationToken);

    private async Task RejectAsync(string presentedHash, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        var state = await tokens.FindAsync(presentedHash, nowUtc, cancellationToken);
        if (state is null) return;

        if (state.IsRotated)
        {
            // Обменянный токен предъявлен снова: им пользуются двое, легитимного владельца не определить.
            // Токены, отозванные выходом или массовым отзывом, сюда не попадают, иначе устаревшая
            // вкладка на другом устройстве обрывала бы новую сессию пользователя.
            var revoked = await tokens.RevokeAllForUserAsync(state.UserId, nowUtc, null, cancellationToken);
            logger.LogWarning(
                "Refresh token reuse detected for user {UserId}, session {SessionId}; revoked {RevokedCount} active tokens",
                state.UserId, state.SessionId, revoked);
            return;
        }

        if (!state.UserIsActive)
            await tokens.RevokeAllForUserAsync(state.UserId, nowUtc, null, cancellationToken);
    }
}
