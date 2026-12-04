using Domain.Auth;
using Domain.Repositories;
using Infrastructure.Database.Connection.Contracts;

namespace Infrastructure.Repositories;

/// <inheritdoc />
public sealed class RefreshTokenRepository : IRefreshTokenRepository
{
    private readonly IAsyncDbConnection _connection;

    public RefreshTokenRepository(IAsyncDbConnection connection)
    {
        _connection = connection;
    }

    /// <inheritdoc />
    public Task<RefreshSession?> RotateAsync(string tokenHash, Guid newTokenId, string newTokenHash,
        DateTimeOffset nowUtc, DateTimeOffset expiresAtUtc, CancellationToken cancellationToken)
    {
        // Один оператор: UPDATE берёт блокировку строки, поэтому параллельный вызов с тем же токеном
        // дождётся фиксации, перепроверит revoked_at_utc IS NULL и ничего не вставит.
        const string sql = """
            WITH used AS (
                UPDATE refresh_tokens t
                SET revoked_at_utc = @NowUtc, replaced_by_token_id = @NewTokenId
                WHERE t.token_hash = @TokenHash AND t.revoked_at_utc IS NULL
                    AND t.expires_at_utc > @NowUtc
                    AND EXISTS (SELECT 1 FROM users u WHERE u.id = t.user_id AND u.is_active)
                RETURNING t.user_id, t.session_id
            ), issued AS (
                INSERT INTO refresh_tokens (id, user_id, token_hash, session_id, created_at_utc, expires_at_utc)
                SELECT @NewTokenId, used.user_id, @NewTokenHash, used.session_id, @NowUtc, @ExpiresAtUtc
                FROM used
                RETURNING user_id, session_id
            )
            SELECT user_id AS "UserId", session_id AS "SessionId" FROM issued;
            """;
        return _connection.QueryFirstOrDefaultAsync<RefreshSession>(sql, new
        {
            TokenHash = tokenHash, NewTokenId = newTokenId, NewTokenHash = newTokenHash,
            NowUtc = nowUtc, ExpiresAtUtc = expiresAtUtc,
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<RefreshTokenState?> FindAsync(string tokenHash, DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT t.user_id AS "UserId", t.session_id AS "SessionId",
                t.revoked_at_utc IS NOT NULL AS "IsRevoked",
                t.replaced_by_token_id IS NOT NULL AS "IsRotated",
                t.expires_at_utc <= @NowUtc AS "IsExpired",
                COALESCE(u.is_active, false) AS "UserIsActive"
            FROM refresh_tokens t
            LEFT JOIN users u ON u.id = t.user_id
            WHERE t.token_hash = @TokenHash;
            """;
        return _connection.QueryFirstOrDefaultAsync<RefreshTokenState>(sql,
            new { TokenHash = tokenHash, NowUtc = nowUtc }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task RevokeSessionAsync(string tokenHash, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        // Выход завершает всю сессию: после ротации в браузере мог остаться как старый, так и новый токен.
        const string sql = """
            UPDATE refresh_tokens t SET revoked_at_utc = @NowUtc
            FROM refresh_tokens presented
            WHERE presented.token_hash = @TokenHash
                AND t.user_id = presented.user_id AND t.session_id = presented.session_id
                AND t.revoked_at_utc IS NULL;
            """;
        await _connection.ExecuteAsync(sql, new { TokenHash = tokenHash, NowUtc = nowUtc }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<int> RevokeAllForUserAsync(Guid userId, DateTimeOffset nowUtc, Guid? exceptSessionId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE refresh_tokens SET revoked_at_utc = @NowUtc
            WHERE user_id = @UserId AND revoked_at_utc IS NULL
                AND (CAST(@ExceptSessionId AS uuid) IS NULL OR session_id <> @ExceptSessionId);
            """;
        return _connection.ExecuteAsync(sql,
            new { UserId = userId, NowUtc = nowUtc, ExceptSessionId = exceptSessionId }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task CreateRefreshTokenAsync(
        RefreshTokenModel refreshTokenModel,
        CancellationToken cancellationToken)
    {
        const string sql = """
                               INSERT INTO refresh_tokens (
                                   id,
                                   user_id,
                                   token_hash,
                                   session_id,
                                   created_at_utc,
                                   expires_at_utc,
                                   revoked_at_utc,
                                   replaced_by_token_id
                               )
                               VALUES (
                                   @Id,
                                   @UserId,
                                   @TokenHash,
                                   @SessionId,
                                   @CreatedAtUtc,
                                   @ExpiresAtUtc,
                                   @RevokedAtUtc,
                                   @ReplacedByTokenId
                               )
                           """;

        await _connection.ExecuteAsync(sql, new
        {
            refreshTokenModel.Id,
            refreshTokenModel.UserId,
            refreshTokenModel.TokenHash,
            refreshTokenModel.SessionId,
            refreshTokenModel.CreatedAtUtc,
            refreshTokenModel.ExpiresAtUtc,
            refreshTokenModel.RevokedAtUtc,
            refreshTokenModel.ReplacedByTokenId
        }, cancellationToken);
    }
}