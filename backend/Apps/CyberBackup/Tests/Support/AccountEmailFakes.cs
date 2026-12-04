using Application.Abstractions.Services.Auth;
using Application.Abstractions.Services.Mail;
using Domain.Auth;
using Domain.Mail;
using Domain.Repositories;

namespace Tests.Support;

// Файл подключается и в Api.Tests (ссылкой из Api.Tests.csproj), поэтому зависит только от Application и Domain.

/// <summary>
/// Часы, которыми управляет тест
/// </summary>
internal sealed class TestClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>
/// Учётная запись в памяти
/// </summary>
internal sealed class AccountRow(Guid id, string email)
{
    public Guid Id { get; } = id;
    public string Email { get; set; } = email;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset? EmailConfirmedAtUtc { get; set; } = DateTimeOffset.UnixEpoch;
    public string? PasswordHash { get; set; }
    public bool MustChangePassword { get; set; } = true;
}

/// <summary>
/// Токены, очередь писем и счётчики в памяти с семантикой SQL из репозиториев CB-20.
/// Блокировки строк в PostgreSQL заменяет lock; атомарность на настоящей базе проверяет Auth.Session.Checks
/// </summary>
internal sealed class InMemoryAccountStore : IUserActionTokenRepository, IEmailOutboxRepository, IRateLimitCounterRepository
{
    private readonly object _gate = new();

    public List<AccountRow> Users { get; } = [];
    public List<TokenRow> Tokens { get; } = [];
    public List<MailRow> Outbox { get; } = [];
    public Dictionary<string, RateLimitCounter> Counters { get; } = new();

    /// <summary>Вызывается после смены пароля по ссылке (API-тесты обновляют пользователя хоста)</summary>
    public Action<Guid, string>? PasswordChanged { get; set; }

    public AccountRow AddUser(string email, Guid? id = null)
    {
        var user = new AccountRow(id ?? Guid.NewGuid(), email);
        lock (_gate) Users.Add(user);
        return user;
    }

    public Task<bool> IssuePasswordResetAsync(string email, NewUserToken token, OutboxEmail mail, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var user = Users.FirstOrDefault(x => string.Equals(x.Email, email, StringComparison.OrdinalIgnoreCase)
                && x.IsActive && x.EmailConfirmedAtUtc is not null);
            return Task.FromResult(user is not null && Issue(user, UserTokenPurpose.PasswordReset, token, mail));
        }
    }

    public Task<bool> IssueEmailConfirmationAsync(Guid userId, NewUserToken token, OutboxEmail mail, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var user = Users.FirstOrDefault(x => x.Id == userId && x.IsActive && x.EmailConfirmedAtUtc is null);
            return Task.FromResult(user is not null && Issue(user, UserTokenPurpose.EmailConfirmation, token, mail));
        }
    }

    public async Task<int> IssueEmailConfirmationsAsync(IReadOnlyCollection<EmailConfirmationIssue> issues, CancellationToken cancellationToken)
    {
        var queued = 0;
        foreach (var issue in issues)
        {
            queued += await IssueEmailConfirmationAsync(issue.UserId, issue.Token, issue.Mail, cancellationToken) ? 1 : 0;
        }

        return queued;
    }

    private bool Issue(AccountRow user, UserTokenPurpose purpose, NewUserToken token, OutboxEmail mail)
    {
        foreach (var previous in Tokens.Where(x => x.UserId == user.Id && x.Purpose == purpose && x.UsedAtUtc is null))
        {
            previous.UsedAtUtc = token.CreatedAtUtc;
        }

        Tokens.Add(new TokenRow(token.Id, user.Id, purpose, token.TokenHash, token.ExpiresAtUtc));
        Outbox.Add(new MailRow(mail.Id, mail.Kind, user.Email, mail.Subject, mail.HtmlBody, mail.TextBody,
            mail.CreatedAtUtc, mail.ExpiresAtUtc));
        return true;
    }

    public Task<UserTokenLookup> FindAsync(UserTokenPurpose purpose, string tokenHash, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var token = Tokens.FirstOrDefault(x => x.Hash == tokenHash && x.Purpose == purpose);
            var user = token is null ? null : Users.FirstOrDefault(x => x.Id == token.UserId);
            if (token is null || user is null || !user.IsActive
                || (purpose == UserTokenPurpose.PasswordReset && user.EmailConfirmedAtUtc is null))
            {
                return Task.FromResult(UserTokenLookup.Invalid);
            }

            var status = token.UsedAtUtc is not null ? UserTokenStatus.Used
                : token.ExpiresAtUtc <= nowUtc ? UserTokenStatus.Expired
                : UserTokenStatus.Valid;
            return Task.FromResult(new UserTokenLookup(status, token.ExpiresAtUtc));
        }
    }

    public Task<PasswordResetResult?> ResetPasswordAsync(string tokenHash, string passwordHash, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        AccountRow? user;
        lock (_gate)
        {
            var token = Consume(UserTokenPurpose.PasswordReset, tokenHash, nowUtc, requireConfirmed: true);
            if (token is null)
            {
                return Task.FromResult<PasswordResetResult?>(null);
            }

            foreach (var other in Tokens.Where(x => x.UserId == token.UserId && x.Purpose == UserTokenPurpose.PasswordReset
                         && x.UsedAtUtc is null))
            {
                other.UsedAtUtc = nowUtc;
            }

            user = Users.Single(x => x.Id == token.UserId);
            user.PasswordHash = passwordHash;
            user.MustChangePassword = false;
        }

        PasswordChanged?.Invoke(user.Id, passwordHash);
        return Task.FromResult<PasswordResetResult?>(new PasswordResetResult(user.Id, user.Email));
    }

    public Task<Guid?> ConfirmEmailAsync(string tokenHash, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var token = Consume(UserTokenPurpose.EmailConfirmation, tokenHash, nowUtc, requireConfirmed: false);
            if (token is null)
            {
                return Task.FromResult<Guid?>(null);
            }

            var user = Users.Single(x => x.Id == token.UserId);
            user.EmailConfirmedAtUtc ??= nowUtc;
            return Task.FromResult<Guid?>(user.Id);
        }
    }

    private TokenRow? Consume(UserTokenPurpose purpose, string tokenHash, DateTimeOffset nowUtc, bool requireConfirmed)
    {
        var token = Tokens.FirstOrDefault(x => x.Hash == tokenHash && x.Purpose == purpose && x.UsedAtUtc is null
            && x.ExpiresAtUtc > nowUtc);
        var user = token is null ? null : Users.FirstOrDefault(x => x.Id == token.UserId);
        if (token is null || user is null || !user.IsActive || (requireConfirmed && user.EmailConfirmedAtUtc is null))
        {
            return null;
        }

        token.UsedAtUtc = nowUtc;
        return token;
    }

    public Task EnqueueAsync(string recipient, OutboxEmail mail, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Outbox.Add(new MailRow(mail.Id, mail.Kind, recipient, mail.Subject, mail.HtmlBody, mail.TextBody,
                mail.CreatedAtUtc, mail.ExpiresAtUtc));
        }

        return Task.CompletedTask;
    }

    public Task<long> CountQueuedAsync(CancellationToken cancellationToken)
    {
        lock (_gate) return Task.FromResult((long)Outbox.Count(x => x.Status is "pending" or "processing"));
    }

    public Task<IReadOnlyList<OutboxMessage>> ClaimAsync(int batchSize, DateTimeOffset nowUtc, TimeSpan lease, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var leaseId = Guid.NewGuid();
            var claimed = Outbox
                .Where(x => x.Status is "pending" or "processing" && x.NextAttemptAtUtc <= nowUtc)
                .OrderBy(x => x.NextAttemptAtUtc)
                .Take(batchSize)
                .ToList();

            foreach (var row in claimed)
            {
                row.Status = "processing";
                row.Attempts++;
                row.LeaseId = leaseId;
                row.NextAttemptAtUtc = nowUtc + lease;
            }

            return Task.FromResult<IReadOnlyList<OutboxMessage>>(claimed
                .Select(x => new OutboxMessage(x.Id, leaseId, x.Kind, x.Recipient, x.Subject, x.HtmlBody, x.TextBody,
                    x.Attempts, x.ExpiresAtUtc))
                .ToList());
        }
    }

    public Task<bool> MarkSentAsync(Guid id, Guid leaseId, DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
        Finish(id, leaseId, row =>
        {
            row.Status = "sent";
            row.SentAtUtc = nowUtc;
            row.HtmlBody = row.TextBody = string.Empty;
        });

    public Task<bool> ScheduleRetryAsync(Guid id, Guid leaseId, DateTimeOffset nextAttemptAtUtc, string error, CancellationToken cancellationToken) =>
        Finish(id, leaseId, row =>
        {
            row.Status = "pending";
            row.NextAttemptAtUtc = nextAttemptAtUtc;
            row.LastError = error;
        });

    public Task<bool> MarkFailedAsync(Guid id, Guid leaseId, DateTimeOffset nowUtc, string error, CancellationToken cancellationToken) =>
        Finish(id, leaseId, row =>
        {
            row.Status = "failed";
            row.LastError = error;
            row.HtmlBody = row.TextBody = string.Empty;
        });

    private Task<bool> Finish(Guid id, Guid leaseId, Action<MailRow> update)
    {
        lock (_gate)
        {
            var row = Outbox.FirstOrDefault(x => x.Id == id && x.LeaseId == leaseId && x.Status == "processing");
            if (row is null)
            {
                return Task.FromResult(false);
            }

            update(row);
            row.LeaseId = null;
            return Task.FromResult(true);
        }
    }

    public Task<RateLimitCounter> HitAsync(string key, DateTimeOffset nowUtc, TimeSpan window, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var next = Counters.TryGetValue(key, out var current) && current.WindowStartedAtUtc > nowUtc - window
                ? current with { Count = current.Count + 1 }
                : new RateLimitCounter(1, nowUtc);
            Counters[key] = next;
            return Task.FromResult(next);
        }
    }

    internal sealed class TokenRow(Guid id, Guid userId, UserTokenPurpose purpose, string hash, DateTimeOffset expiresAtUtc)
    {
        public Guid Id { get; } = id;
        public Guid UserId { get; } = userId;
        public UserTokenPurpose Purpose { get; } = purpose;
        public string Hash { get; } = hash;
        public DateTimeOffset ExpiresAtUtc { get; set; } = expiresAtUtc;
        public DateTimeOffset? UsedAtUtc { get; set; }
    }

    internal sealed class MailRow(Guid id, string kind, string recipient, string subject, string htmlBody, string textBody,
        DateTimeOffset createdAtUtc, DateTimeOffset? expiresAtUtc)
    {
        public Guid Id { get; } = id;
        public string Kind { get; } = kind;
        public string Recipient { get; } = recipient;
        public string Subject { get; } = subject;
        public string HtmlBody { get; set; } = htmlBody;
        public string TextBody { get; set; } = textBody;
        public string Status { get; set; } = "pending";
        public int Attempts { get; set; }
        public Guid? LeaseId { get; set; }
        public DateTimeOffset NextAttemptAtUtc { get; set; } = createdAtUtc;
        public DateTimeOffset? ExpiresAtUtc { get; } = expiresAtUtc;
        public DateTimeOffset? SentAtUtc { get; set; }
        public string? LastError { get; set; }
    }
}

/// <summary>
/// Отправитель, который запоминает письма и может падать заданное число раз
/// </summary>
internal sealed class FakeEmailSender : IEmailSender
{
    public List<EmailMessage> Sent { get; } = [];

    /// <summary>Сколько следующих отправок завершатся ошибкой</summary>
    public int FailNext { get; set; }

    public Exception Failure { get; set; } = new EmailDeliveryException(new IOException("connection reset by smtp.example.com"));

    public Task<string> SendAsync(string recipient, string subject, string text, CancellationToken cancellationToken) =>
        SendAsync(new EmailMessage(recipient, subject, text, text), cancellationToken);

    public Task<string> SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        lock (Sent)
        {
            if (FailNext > 0)
            {
                FailNext--;
                throw Failure;
            }

            Sent.Add(message);
            return Task.FromResult($"<{Guid.NewGuid():N}@test>");
        }
    }
}

/// <summary>
/// Запоминает, кому отправлено письмо подтверждения
/// </summary>
internal sealed class RecordingEmailConfirmationService : IEmailConfirmationService
{
    public List<Guid> Requested { get; } = [];

    public Task<bool> SendAsync(Guid userId, CancellationToken cancellationToken)
    {
        Requested.Add(userId);
        return Task.FromResult(true);
    }

    public Task TrySendAsync(Guid userId, CancellationToken cancellationToken) => SendAsync(userId, cancellationToken);

    public Task TrySendManyAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
    {
        Requested.AddRange(userIds);
        return Task.CompletedTask;
    }
}
