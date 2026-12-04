using Domain.Auth;

namespace Domain.Repositories;

/// <summary>
/// Репозиторий refresh token
/// </summary>
public interface IRefreshTokenRepository
{
    /// <summary>
    /// Атомарно заменить активный токен новым: старый помечается отозванным и ссылается на новый.
    /// Истёкшие, отозванные токены и токены неактивных пользователей не ротируются.
    /// Из параллельных вызовов с одним токеном успешен только один.
    /// </summary>
    /// <returns>Данные сессии или <c>null</c>, если токен нельзя использовать.</returns>
    Task<RefreshSession?> RotateAsync(string tokenHash, Guid newTokenId, string newTokenHash,
        DateTimeOffset nowUtc, DateTimeOffset expiresAtUtc, CancellationToken cancellationToken);

    /// <summary>Найти токен по хэшу, чтобы понять, почему его нельзя использовать.</summary>
    Task<RefreshTokenState?> FindAsync(string tokenHash, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Отозвать все активные токены сессии, к которой относится токен (выход).</summary>
    Task RevokeSessionAsync(string tokenHash, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Отозвать все активные токены пользователя, кроме токенов сессии <paramref name="exceptSessionId"/>.</summary>
    /// <returns>Количество отозванных токенов.</returns>
    Task<int> RevokeAllForUserAsync(Guid userId, DateTimeOffset nowUtc, Guid? exceptSessionId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Создать refresh token
    /// </summary>
    Task CreateRefreshTokenAsync(
        RefreshTokenModel refreshTokenModel,
        CancellationToken cancellationToken);
}

/// <summary>Данные активной auth-сессии.</summary>
public sealed record RefreshSession(Guid UserId, Guid SessionId);

/// <summary>Состояние сохранённого refresh token.</summary>
/// <param name="IsRotated">Токен уже обменян на новый: повторное предъявление — признак кражи.</param>
public sealed record RefreshTokenState(
    Guid UserId,
    Guid SessionId,
    bool IsRevoked,
    bool IsRotated,
    bool IsExpired,
    bool UserIsActive);
