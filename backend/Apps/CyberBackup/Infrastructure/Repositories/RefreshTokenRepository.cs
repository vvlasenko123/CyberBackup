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
    public Task<RefreshSession?> ExtendAsync(string tokenHash, DateTimeOffset nowUtc,
        DateTimeOffset expiresAtUtc, CancellationToken cancellationToken)
    {
        // Один UPDATE исключает восстановление отозванного/истёкшего токена.
        // Стабильный refresh token позволяет продлевать одну сессию из нескольких вкладок.
        const string sql = """
            UPDATE refresh_tokens t
            SET expires_at_utc = GREATEST(t.expires_at_utc, @ExpiresAtUtc)
            WHERE token_hash = @TokenHash AND revoked_at_utc IS NULL
                AND expires_at_utc > @NowUtc
                AND EXISTS (SELECT 1 FROM users u WHERE u.id = t.user_id AND u.is_active)
            RETURNING user_id AS "UserId", session_id AS "SessionId";
            """;
        return _connection.QueryFirstOrDefaultAsync<RefreshSession>(sql,
            new { TokenHash = tokenHash, NowUtc = nowUtc, ExpiresAtUtc = expiresAtUtc }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task RevokeAsync(string tokenHash, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE refresh_tokens SET revoked_at_utc = @NowUtc
            WHERE token_hash = @TokenHash AND revoked_at_utc IS NULL;
            """;
        await _connection.ExecuteAsync(sql, new { TokenHash = tokenHash, NowUtc = nowUtc }, cancellationToken);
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