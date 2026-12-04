using Application.Abstractions.Services.Mail;
using Dapper;
using Domain.Auth;
using Domain.Mail;
using Domain.Repositories;
using Infrastructure.Database.Connection.Contracts;

namespace Infrastructure.Repositories;

/// <inheritdoc />
public sealed class UserActionTokenRepository : IUserActionTokenRepository
{
    private readonly IAsyncDbConnection _connection;
    private readonly EmailBodyProtector _protector;

    public UserActionTokenRepository(IAsyncDbConnection connection, EmailBodyProtector protector)
    {
        _connection = connection;
        _protector = protector;
    }

    /// <inheritdoc />
    public async Task<bool> IssuePasswordResetAsync(string email, NewUserToken token, OutboxEmail mail,
        CancellationToken cancellationToken)
    {
        // target — ix_users_email_lower; superseded — ix_user_action_tokens_user_purpose_active.
        // Data-modifying CTE выполняются, даже если на них нет ссылок
        const string sql = """
            WITH target AS (
                SELECT id, email FROM users
                WHERE LOWER(email) = LOWER(@Email) AND is_active AND email_confirmed_at_utc IS NOT NULL
                ORDER BY created_at
                LIMIT 1
            ), superseded AS (
                UPDATE user_action_tokens t SET used_at_utc = @NowUtc
                FROM target
                WHERE t.user_id = target.id AND t.purpose = @Purpose AND t.used_at_utc IS NULL
            ), issued AS (
                INSERT INTO user_action_tokens (id, user_id, purpose, token_hash, created_at_utc, expires_at_utc)
                SELECT @TokenId, target.id, @Purpose, @TokenHash, @NowUtc, @ExpiresAtUtc FROM target
                RETURNING user_id
            ), queued AS (
                INSERT INTO email_outbox (id, kind, recipient, subject, html_body, text_body, status, attempts,
                    next_attempt_at_utc, created_at_utc, expires_at_utc)
                SELECT @MailId, @Kind, target.email, @Subject, @HtmlBody, @TextBody, 'pending', 0,
                    @NowUtc, @NowUtc, @MailExpiresAtUtc
                FROM target JOIN issued ON issued.user_id = target.id
                RETURNING id
            )
            SELECT COUNT(*) FROM queued;
            """;

        return await _connection.QueryFirstOrDefaultAsync<long>(sql, Parameters(UserTokenPurpose.PasswordReset, token, mail,
            new { Email = email }), cancellationToken) > 0;
    }

    /// <inheritdoc />
    public async Task<bool> IssueEmailConfirmationAsync(Guid userId, NewUserToken token, OutboxEmail mail,
        CancellationToken cancellationToken)
    {
        const string sql = """
            WITH target AS (
                SELECT id, email FROM users
                WHERE id = @UserId AND is_active AND email_confirmed_at_utc IS NULL
            ), superseded AS (
                UPDATE user_action_tokens t SET used_at_utc = @NowUtc
                FROM target
                WHERE t.user_id = target.id AND t.purpose = @Purpose AND t.used_at_utc IS NULL
            ), issued AS (
                INSERT INTO user_action_tokens (id, user_id, purpose, token_hash, created_at_utc, expires_at_utc)
                SELECT @TokenId, target.id, @Purpose, @TokenHash, @NowUtc, @ExpiresAtUtc FROM target
                RETURNING user_id
            ), queued AS (
                INSERT INTO email_outbox (id, kind, recipient, subject, html_body, text_body, status, attempts,
                    next_attempt_at_utc, created_at_utc, expires_at_utc)
                SELECT @MailId, @Kind, target.email, @Subject, @HtmlBody, @TextBody, 'pending', 0,
                    @NowUtc, @NowUtc, @MailExpiresAtUtc
                FROM target JOIN issued ON issued.user_id = target.id
                RETURNING id
            )
            SELECT COUNT(*) FROM queued;
            """;

        return await _connection.QueryFirstOrDefaultAsync<long>(sql, Parameters(UserTokenPurpose.EmailConfirmation, token,
            mail, new { UserId = userId }), cancellationToken) > 0;
    }

    /// <inheritdoc />
    public async Task<int> IssueEmailConfirmationsAsync(IReadOnlyCollection<EmailConfirmationIssue> issues,
        CancellationToken cancellationToken)
    {
        // Как IssueEmailConfirmationAsync, но для всей пачки: строки входа разворачиваются unnest,
        // target — по первичному ключу users, superseded — ix_user_action_tokens_user_purpose_active
        const string sql = """
            WITH input AS (
                SELECT * FROM unnest(@UserIds, @TokenIds, @TokenHashes, @NowUtc, @ExpiresAtUtc,
                                     @MailIds, @Kinds, @Subjects, @HtmlBodies, @TextBodies, @MailExpiresAtUtc)
                    AS t(user_id, token_id, token_hash, now_utc, expires_at_utc,
                         mail_id, kind, subject, html_body, text_body, mail_expires_at_utc)
            ), target AS (
                SELECT i.*, u.email FROM input i
                JOIN users u ON u.id = i.user_id AND u.is_active AND u.email_confirmed_at_utc IS NULL
            ), superseded AS (
                UPDATE user_action_tokens t SET used_at_utc = target.now_utc
                FROM target
                WHERE t.user_id = target.user_id AND t.purpose = 2 AND t.used_at_utc IS NULL
            ), issued AS (
                INSERT INTO user_action_tokens (id, user_id, purpose, token_hash, created_at_utc, expires_at_utc)
                SELECT token_id, user_id, 2, token_hash, now_utc, expires_at_utc FROM target
                RETURNING user_id
            ), queued AS (
                INSERT INTO email_outbox (id, kind, recipient, subject, html_body, text_body, status, attempts,
                    next_attempt_at_utc, created_at_utc, expires_at_utc)
                SELECT target.mail_id, target.kind, target.email, target.subject, target.html_body, target.text_body,
                    'pending', 0, target.now_utc, target.now_utc, target.mail_expires_at_utc
                FROM target JOIN issued ON issued.user_id = target.user_id
                RETURNING id
            )
            SELECT COUNT(*) FROM queued;
            """;

        if (issues.Count == 0)
        {
            return 0;
        }

        var queued = await _connection.QueryFirstOrDefaultAsync<long>(sql, new
        {
            UserIds = issues.Select(x => x.UserId).ToArray(),
            TokenIds = issues.Select(x => x.Token.Id).ToArray(),
            TokenHashes = issues.Select(x => x.Token.TokenHash).ToArray(),
            NowUtc = issues.Select(x => x.Token.CreatedAtUtc).ToArray(),
            ExpiresAtUtc = issues.Select(x => x.Token.ExpiresAtUtc).ToArray(),
            MailIds = issues.Select(x => x.Mail.Id).ToArray(),
            Kinds = issues.Select(x => x.Mail.Kind).ToArray(),
            Subjects = issues.Select(x => x.Mail.Subject).ToArray(),
            HtmlBodies = issues.Select(x => _protector.Protect(x.Mail.Id, x.Mail.HtmlBody)).ToArray(),
            TextBodies = issues.Select(x => _protector.Protect(x.Mail.Id, x.Mail.TextBody)).ToArray(),
            MailExpiresAtUtc = issues.Select(x => x.Mail.ExpiresAtUtc).ToArray()
        }, cancellationToken);

        return (int)queued;
    }

    /// <inheritdoc />
    public async Task<UserTokenLookup> FindAsync(UserTokenPurpose purpose, string tokenHash, DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        // ux_user_action_tokens_token_hash
        const string sql = """
            SELECT t.expires_at_utc AS "ExpiresAtUtc",
                t.used_at_utc IS NOT NULL AS "IsUsed",
                t.expires_at_utc <= @NowUtc AS "IsExpired",
                u.is_active AND (t.purpose <> 1 OR u.email_confirmed_at_utc IS NOT NULL) AS "IsUsable"
            FROM user_action_tokens t
            JOIN users u ON u.id = t.user_id
            WHERE t.token_hash = @TokenHash AND t.purpose = @Purpose;
            """;

        var row = await _connection.QueryFirstOrDefaultAsync<TokenRow>(sql,
            new { TokenHash = tokenHash, Purpose = (short)purpose, NowUtc = nowUtc }, cancellationToken);

        if (row is null || !row.IsUsable)
        {
            return UserTokenLookup.Invalid;
        }

        var status = row.IsUsed ? UserTokenStatus.Used
            : row.IsExpired ? UserTokenStatus.Expired
            : UserTokenStatus.Valid;

        return new UserTokenLookup(status, row.ExpiresAtUtc);
    }

    /// <inheritdoc />
    public Task<PasswordResetResult?> ResetPasswordAsync(string tokenHash, string passwordHash, DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        // UPDATE блокирует строку токена: параллельный вызов дождётся фиксации, перепроверит used_at_utc IS NULL
        // и ничего не изменит. Прочие активные токены сброса пользователя гасятся тем же оператором
        const string sql = """
            WITH consumed AS (
                UPDATE user_action_tokens t SET used_at_utc = @NowUtc
                FROM users u
                WHERE t.token_hash = @TokenHash AND t.purpose = 1 AND t.used_at_utc IS NULL
                    AND t.expires_at_utc > @NowUtc
                    AND u.id = t.user_id AND u.is_active AND u.email_confirmed_at_utc IS NOT NULL
                RETURNING t.id, t.user_id
            ), others AS (
                UPDATE user_action_tokens o SET used_at_utc = @NowUtc
                FROM consumed
                WHERE o.user_id = consumed.user_id AND o.purpose = 1 AND o.used_at_utc IS NULL AND o.id <> consumed.id
            )
            UPDATE users SET password = @PasswordHash, must_change_password = false, updated_at = @NowUtc
            FROM consumed
            WHERE users.id = consumed.user_id
            RETURNING users.id AS "UserId", users.email AS "Email";
            """;

        return _connection.QueryFirstOrDefaultAsync<PasswordResetResult>(sql,
            new { TokenHash = tokenHash, PasswordHash = passwordHash, NowUtc = nowUtc }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<Guid?> ConfirmEmailAsync(string tokenHash, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        const string sql = """
            WITH consumed AS (
                UPDATE user_action_tokens t SET used_at_utc = @NowUtc
                FROM users u
                WHERE t.token_hash = @TokenHash AND t.purpose = 2 AND t.used_at_utc IS NULL
                    AND t.expires_at_utc > @NowUtc
                    AND u.id = t.user_id AND u.is_active
                RETURNING t.user_id
            )
            UPDATE users SET email_confirmed_at_utc = COALESCE(users.email_confirmed_at_utc, @NowUtc)
            FROM consumed
            WHERE users.id = consumed.user_id
            RETURNING users.id;
            """;

        return _connection.QueryFirstOrDefaultAsync<Guid?>(sql, new { TokenHash = tokenHash, NowUtc = nowUtc },
            cancellationToken);
    }

    private DynamicParameters Parameters(UserTokenPurpose purpose, NewUserToken token, OutboxEmail mail,
        object target)
    {
        var parameters = new DynamicParameters(new
        {
            Purpose = (short)purpose,
            TokenId = token.Id,
            token.TokenHash,
            NowUtc = token.CreatedAtUtc,
            token.ExpiresAtUtc,
            MailId = mail.Id,
            mail.Kind,
            mail.Subject,
            HtmlBody = _protector.Protect(mail.Id, mail.HtmlBody),
            TextBody = _protector.Protect(mail.Id, mail.TextBody),
            MailExpiresAtUtc = mail.ExpiresAtUtc
        });
        parameters.AddDynamicParams(target);

        return parameters;
    }

    private sealed class TokenRow
    {
        public DateTimeOffset ExpiresAtUtc { get; init; }

        public bool IsUsed { get; init; }

        public bool IsExpired { get; init; }

        public bool IsUsable { get; init; }
    }
}
