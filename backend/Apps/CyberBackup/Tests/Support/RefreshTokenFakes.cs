using Domain.Auth;
using Domain.Repositories;

namespace Tests.Support;

/// <summary>
/// Refresh-токены в памяти с той же семантикой, что у SQL в RefreshTokenRepository.
/// Атомарность UPDATE ... RETURNING моделируется lock-ом
/// </summary>
internal sealed class InMemoryRefreshTokenRepository : IRefreshTokenRepository
{
    private readonly object _gate = new();
    private readonly List<Row> _rows = [];

    /// <summary>Активен ли пользователь (аналог users.is_active); удалённый — false</summary>
    public Func<Guid, bool> IsUserActive { get; set; } = _ => true;

    public List<(Guid UserId, Guid? ExceptSessionId)> RevokeAllCalls { get; } = [];

    public void Add(Guid userId, string hash, Guid sessionId, DateTimeOffset expiresAtUtc)
    {
        lock (_gate)
        {
            _rows.Add(new Row(Guid.NewGuid(), userId, hash, sessionId, expiresAtUtc));
        }
    }

    public IReadOnlyList<Row> Rows
    {
        get { lock (_gate) return _rows.ToList(); }
    }

    public bool IsActive(string hash, DateTimeOffset nowUtc)
    {
        lock (_gate)
        {
            var row = _rows.SingleOrDefault(x => x.Hash == hash);
            return row is { RevokedAtUtc: null } && row.ExpiresAtUtc > nowUtc;
        }
    }

    public Task<RefreshSession?> RotateAsync(string tokenHash, Guid newTokenId, string newTokenHash,
        DateTimeOffset nowUtc, DateTimeOffset expiresAtUtc, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var row = _rows.SingleOrDefault(x => x.Hash == tokenHash);
            if (row is null || row.RevokedAtUtc is not null || row.ExpiresAtUtc <= nowUtc || !IsUserActive(row.UserId))
                return Task.FromResult<RefreshSession?>(null);

            row.RevokedAtUtc = nowUtc;
            row.ReplacedBy = newTokenId;
            _rows.Add(new Row(newTokenId, row.UserId, newTokenHash, row.SessionId, expiresAtUtc));
            return Task.FromResult<RefreshSession?>(new RefreshSession(row.UserId, row.SessionId));
        }
    }

    public Task<RefreshTokenState?> FindAsync(string tokenHash, DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var row = _rows.SingleOrDefault(x => x.Hash == tokenHash);
            return Task.FromResult(row is null ? null : new RefreshTokenState(row.UserId, row.SessionId,
                row.RevokedAtUtc is not null, row.ReplacedBy is not null, row.ExpiresAtUtc <= nowUtc,
                IsUserActive(row.UserId)));
        }
    }

    public Task RevokeSessionAsync(string tokenHash, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var presented = _rows.SingleOrDefault(x => x.Hash == tokenHash);
            if (presented is not null)
            {
                foreach (var row in _rows.Where(x => x.UserId == presented.UserId
                             && x.SessionId == presented.SessionId && x.RevokedAtUtc is null))
                    row.RevokedAtUtc = nowUtc;
            }
        }

        return Task.CompletedTask;
    }

    public Task<int> RevokeAllForUserAsync(Guid userId, DateTimeOffset nowUtc, Guid? exceptSessionId,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            RevokeAllCalls.Add((userId, exceptSessionId));
            var count = 0;
            foreach (var row in _rows.Where(x => x.UserId == userId && x.RevokedAtUtc is null
                         && (exceptSessionId is null || x.SessionId != exceptSessionId)))
            {
                row.RevokedAtUtc = nowUtc;
                count++;
            }

            return Task.FromResult(count);
        }
    }

    public Task CreateRefreshTokenAsync(RefreshTokenModel refreshTokenModel, CancellationToken cancellationToken)
    {
        Add(refreshTokenModel.UserId, refreshTokenModel.TokenHash, refreshTokenModel.SessionId,
            refreshTokenModel.ExpiresAtUtc);
        return Task.CompletedTask;
    }

    internal sealed class Row(Guid id, Guid userId, string hash, Guid sessionId, DateTimeOffset expiresAtUtc)
    {
        public Guid Id { get; } = id;
        public Guid UserId { get; } = userId;
        public string Hash { get; } = hash;
        public Guid SessionId { get; } = sessionId;
        public DateTimeOffset ExpiresAtUtc { get; } = expiresAtUtc;
        public DateTimeOffset? RevokedAtUtc { get; set; }
        public Guid? ReplacedBy { get; set; }
    }
}
