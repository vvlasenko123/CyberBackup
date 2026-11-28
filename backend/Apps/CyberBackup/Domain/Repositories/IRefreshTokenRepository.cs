using Domain.Auth;

namespace Domain.Repositories;

/// <summary>
/// Репозиторий refresh token
/// </summary>
public interface IRefreshTokenRepository
{
    /// <summary>Продлить активную сессию. Истёкшие и отозванные токены не продлеваются.</summary>
    Task<RefreshSession?> ExtendAsync(string tokenHash, DateTimeOffset nowUtc,
        DateTimeOffset expiresAtUtc, CancellationToken cancellationToken);

    /// <summary>Отозвать сессию при выходе.</summary>
    Task RevokeAsync(string tokenHash, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>
    /// Создать refresh token
    /// </summary>
    Task CreateRefreshTokenAsync(
        RefreshTokenModel refreshTokenModel,
        CancellationToken cancellationToken);
}
/// <summary>Данные активной auth-сессии.</summary>
public sealed record RefreshSession(Guid UserId, Guid SessionId);
