using System.Collections.Concurrent;
using Application.Abstractions.Services.Auth;
using Application.Abstractions.Services.Mail;
using Domain.Auth;
using Domain.Mail;
using Domain.User;
using Domain.User.Enums;
using Domain.User.ValueObjects;
using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Migrations;
using Infrastructure.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

/// <summary>
/// CB-20 на настоящем PostgreSQL: схема из SQL миграций, одноразовые ссылки, очередь писем с SKIP LOCKED,
/// атомарные счётчики частоты
/// </summary>
static class AccountEmailChecks
{
    public static async Task RunAsync(IAsyncDbConnection db)
    {
        var users = new UserRepository(db);
        var now = DateTimeOffset.UtcNow;
        var legacyId = Guid.NewGuid();
        await users.CreateUserAsync(new UserModel(legacyId, new Email("legacy@example.com"), new FullName("Legacy User"),
            new PasswordHash("old-hash"), UserRole.Student, true, true, null, now, now, null, null, null, null, null), default);

        await db.ExecuteAsync(AddEmailConfirmationToUsers_202612012001.UpSql, null, default);
        await db.ExecuteAsync(CreateUserActionTokens_202612012002.UpSql, null, default);
        await db.ExecuteAsync(CreateEmailOutbox_202612012003.UpSql, null, default);
        await db.ExecuteAsync(CreateRateLimitCounters_202612012004.UpSql, null, default);
        Check(await db.QueryFirstOrDefaultAsync<bool>(
            "SELECT email_confirmed_at_utc IS NOT NULL FROM users WHERE id = @Id", new { Id = legacyId }, default),
            "existing accounts are confirmed by the migration");

        var protector = new EmailBodyProtector(Options.Create(new EmailOutboxOptions
        {
            BodyEncryptionKey = Convert.ToBase64String(new byte[EmailOutboxOptions.BodyEncryptionKeyBytes])
        }));
        var tokens = new UserActionTokenRepository(db, protector);
        var outbox = new EmailOutboxRepository(db, protector);

        // Новая учётная запись после миграции не подтверждена и не может запросить сброс
        var freshId = Guid.NewGuid();
        await users.CreateUserAsync(new UserModel(freshId, new Email("fresh@example.com"), new FullName("Fresh User"),
            new PasswordHash("hash"), UserRole.Student, true, false, null, now, now, null, null, null, null, null), default);
        Check(!await tokens.IssuePasswordResetAsync("fresh@example.com", Token(now, out _), Mail(now), default),
            "unconfirmed address cannot request a reset");
        Check(!await tokens.IssuePasswordResetAsync("nobody@example.com", Token(now, out _), Mail(now), default),
            "unknown address queues nothing");
        Check(await Count(db, "email_outbox") == 0 && await Count(db, "user_action_tokens") == 0,
            "silent requests leave no rows");

        // Подтверждение адреса: письмо, параллельное погашение одной ссылки — успешно ровно одно
        Check(await tokens.IssueEmailConfirmationAsync(freshId, Token(now, out var confirmToken), Mail(now), default),
            "confirmation email queued for a new address");
        var confirmHash = AccountTokens.Hash(confirmToken);
        var confirmed = await Race(() => tokens.ConfirmEmailAsync(confirmHash, DateTimeOffset.UtcNow, default));
        Check(confirmed == 1, "concurrent confirmation with one link succeeds exactly once");
        Check(!await tokens.IssueEmailConfirmationAsync(freshId, Token(now, out _), Mail(now), default),
            "confirmed address gets no more confirmation emails");

        // Сброс: письмо уходит на адрес из базы, новый запрос гасит прежнюю ссылку
        Check(await tokens.IssuePasswordResetAsync("LEGACY@example.com", Token(now, out var first), Mail(now), default),
            "reset email queued for a confirmed address, case-insensitive");
        Check(await db.QueryFirstOrDefaultAsync<long>("SELECT count(*) FROM email_outbox WHERE recipient = 'legacy@example.com'",
            null, default) == 1, "recipient is taken from the database");
        Check(await tokens.IssuePasswordResetAsync("legacy@example.com", Token(now, out var second), Mail(now), default),
            "second reset request accepted");
        Check((await tokens.FindAsync(UserTokenPurpose.PasswordReset, AccountTokens.Hash(first), now, default)).Status
            == UserTokenStatus.Used, "new request supersedes the previous link");
        Check(await db.QueryFirstOrDefaultAsync<long>(
            "SELECT count(*) FROM user_action_tokens WHERE user_id = @Id AND purpose = 1 AND used_at_utc IS NULL",
            new { Id = legacyId }, default) == 1, "only one active reset link per user");
        Check(await db.QueryFirstOrDefaultAsync<long>("SELECT count(*) FROM user_action_tokens WHERE token_hash = @T",
            new { T = second }, default) == 0, "raw token is never stored");
        Check(await db.QueryFirstOrDefaultAsync<long>(
            "SELECT count(*) FROM email_outbox WHERE html_body NOT LIKE 'enc:v1:%' OR text_body NOT LIKE 'enc:v1:%'"
            + " OR html_body LIKE '%html%' OR text_body LIKE '%text%'", null, default) == 0,
            "queued email bodies are stored encrypted");

        var secondHash = AccountTokens.Hash(second);
        Check(await tokens.ResetPasswordAsync(secondHash, "new-hash", now.AddMinutes(31), default) is null,
            "expired link cannot reset the password");
        var winners = await Race(async () =>
            (await tokens.ResetPasswordAsync(secondHash, "new-hash", DateTimeOffset.UtcNow, default))?.UserId);
        Check(winners == 1, "concurrent resets with one link succeed exactly once");
        Check(await db.QueryFirstOrDefaultAsync<bool>(
            "SELECT password = 'new-hash' AND NOT must_change_password FROM users WHERE id = @Id", new { Id = legacyId }, default),
            "reset changes the password and clears the first-login requirement");
        Check(await tokens.ResetPasswordAsync(secondHash, "other-hash", DateTimeOffset.UtcNow, default) is null,
            "used link cannot be replayed");

        // Смена адреса администратором снимает подтверждение и гасит ссылки, отправленные на прежний адрес
        await tokens.IssuePasswordResetAsync("legacy@example.com", Token(now, out var pending), Mail(now), default);
        var legacy = (await users.GetByIdAsync(legacyId, default))!;
        await users.UpdateUserAsync(new UserModel(legacy.Id, new Email("renamed@example.com"), legacy.FullName, legacy.Password,
            legacy.Role, legacy.IsActive, legacy.MustChangePassword, legacy.CreatedBy, legacy.CreatedAt, now,
            legacy.AvatarPath, legacy.AvatarUpdatedAt, legacy.Phone, legacy.Telegram, legacy.Vk, legacy.About), default);
        Check(await db.QueryFirstOrDefaultAsync<bool>(
            "SELECT email_confirmed_at_utc IS NULL FROM users WHERE id = @Id", new { Id = legacyId }, default),
            "changing the address clears its confirmation");
        Check(await tokens.ResetPasswordAsync(AccountTokens.Hash(pending), "x", DateTimeOffset.UtcNow, default) is null,
            "links sent to the previous address stop working");

        // Счётчики частоты: параллельные запросы получают разные номера, окно сбрасывается
        var counters = new RateLimitCounterRepository(db);
        var counts = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ =>
            Task.Run(() => counters.HitAsync("k", now, TimeSpan.FromHours(1), default))));
        Check(counts.Select(x => x.Count).OrderBy(x => x).SequenceEqual(Enumerable.Range(1, 20)),
            "concurrent rate-limit hits are counted atomically");
        Check((await counters.HitAsync("k", now.AddHours(1), TimeSpan.FromHours(1), default)).Count == 1,
            "rate-limit window restarts");

        // Очередь: четыре обработчика разбирают 60 писем, каждое отправляется ровно один раз
        await db.ExecuteAsync("DELETE FROM email_outbox", null, default);
        for (var i = 0; i < 60; i++)
        {
            await outbox.EnqueueAsync($"user{i}@example.com", Mail(DateTimeOffset.UtcNow, subject: $"mail-{i}"), default);
        }

        var sender = new CountingSender();
        var options = Options.Create(new EmailOutboxOptions { BatchSize = 5 });
        var workers = Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
        {
            var processor = new EmailOutboxProcessor(new EmailOutboxRepository(db, protector), sender, protector,
                TimeProvider.System, options, NullLogger<EmailOutboxProcessor>.Instance);
            while (await processor.ProcessBatchAsync(default) > 0)
            {
            }
        })).ToArray();
        await Task.WhenAll(workers);
        Check(sender.Sent.Count == 60 && sender.Sent.Values.All(x => x == 1),
            "SKIP LOCKED: concurrent workers never send one email twice");
        Check(sender.Bodies.All(x => x == "text"), "worker decrypts bodies before sending");
        Check(await db.QueryFirstOrDefaultAsync<long>(
            "SELECT count(*) FROM email_outbox WHERE status = 'sent' AND html_body = '' AND text_body = ''", null, default) == 60,
            "sent emails are marked and their bodies erased");

        // Аренда: письмо упавшего обработчика возвращается после её истечения, старый арендатор не может отметить его
        await outbox.EnqueueAsync("lease@example.com", Mail(now, subject: "lease"), default);
        var lease = TimeSpan.FromSeconds(60);
        var claimed = await outbox.ClaimAsync(10, now, lease, default);
        Check(claimed.Count == 1 && (await outbox.ClaimAsync(10, now.AddSeconds(30), lease, default)).Count == 0,
            "leased email is invisible to other workers");
        var reclaimed = await outbox.ClaimAsync(10, now.AddSeconds(61), lease, default);
        Check(reclaimed.Count == 1 && reclaimed[0].Attempts == 2, "email returns to the queue after the lease expires");
        Check(!await outbox.MarkSentAsync(claimed[0].Id, claimed[0].LeaseId, now, default),
            "stale lease holder cannot finish the email");
        Check(await outbox.ScheduleRetryAsync(reclaimed[0].Id, reclaimed[0].LeaseId, now.AddMinutes(5), "smtp_error", default),
            "current lease holder schedules a retry");
        Check((await outbox.ClaimAsync(10, now.AddMinutes(4), lease, default)).Count == 0
            && (await outbox.ClaimAsync(10, now.AddMinutes(5), lease, default)).Count == 1, "retry waits for its delay");

        // Фоновая очистка пачками: истёкшие refresh-токены и ссылки уходят, действующие остаются
        await db.ExecuteAsync(AddRefreshTokenExpiryIndex_202612012005.UpSql, null, default);
        var old = now.AddDays(-2);
        for (var i = 0; i < 5; i++)
        {
            await db.ExecuteAsync("""
                INSERT INTO refresh_tokens (id, user_id, token_hash, session_id, created_at_utc, expires_at_utc)
                VALUES (@Id, @UserId, @Hash, @Session, @Old, @Old);
                INSERT INTO user_action_tokens (id, user_id, purpose, token_hash, created_at_utc, expires_at_utc, used_at_utc)
                VALUES (@Id, @UserId, 1, @Hash, @Old, @Old, @Old);
                """, new { Id = Guid.NewGuid(), UserId = legacyId, Hash = "purge-" + i, Session = Guid.NewGuid(), Old = old }, default);
        }
        var keptRefresh = await db.QueryFirstOrDefaultAsync<long>(
            "SELECT count(*) FROM refresh_tokens WHERE expires_at_utc >= @Cutoff", new { Cutoff = now.AddDays(-1) }, default);
        var keptLinks = await db.QueryFirstOrDefaultAsync<long>(
            "SELECT count(*) FROM user_action_tokens WHERE expires_at_utc >= @Cutoff", new { Cutoff = now.AddDays(-1) }, default);
        var housekeeping = new AuthHousekeepingService(new AuthHousekeepingRepository(db), TimeProvider.System,
            Options.Create(new AuthHousekeepingOptions { BatchSize = 2 }), NullLogger<AuthHousekeepingService>.Instance);
        var purged = await housekeeping.RunOnceAsync(default);
        Check(purged.RefreshTokens >= 5 && purged.UserActionTokens >= 5, "expired tokens and used links are purged in batches");
        Check(await db.QueryFirstOrDefaultAsync<long>("SELECT count(*) FROM refresh_tokens", null, default) == keptRefresh
            && await db.QueryFirstOrDefaultAsync<long>("SELECT count(*) FROM user_action_tokens", null, default) == keptLinks,
            "purge keeps tokens that are still within the retention window");

        Console.WriteLine("Passed: CB-20 migrations, silent reset requests, confirmation and reset link races, link supersede/expiry/replay, address change, atomic rate-limit counters, SKIP LOCKED outbox with leases, batched purge.");
    }

    private static NewUserToken Token(DateTimeOffset now, out string token)
    {
        var created = AccountTokens.Create();
        token = created.Token;
        return new NewUserToken(Guid.NewGuid(), created.Hash, now, now.AddMinutes(30));
    }

    private static OutboxEmail Mail(DateTimeOffset now, string subject = "subject") =>
        new(Guid.NewGuid(), "password_reset", subject, "<p>html</p>", "text", now, now.AddMinutes(30));

    private static Task<long> Count(IAsyncDbConnection db, string table) =>
        db.QueryFirstOrDefaultAsync<long>($"SELECT count(*) FROM {table}", null, default);

    private static async Task<int> Race(Func<Task<Guid?>> action)
    {
        using var start = new ManualResetEventSlim(false);
        var racers = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            start.Wait();
            return await action();
        })).ToArray();
        start.Set();
        return (await Task.WhenAll(racers)).Count(x => x is not null);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Failed: " + message);
    }

    private sealed class CountingSender : IEmailSender
    {
        public ConcurrentDictionary<string, int> Sent { get; } = new();

        public ConcurrentBag<string> Bodies { get; } = new();

        public Task<string> SendAsync(string recipient, string subject, string text, CancellationToken cancellationToken) =>
            SendAsync(new EmailMessage(recipient, subject, text, text), cancellationToken);

        public async Task<string> SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            await Task.Delay(5, cancellationToken);
            Sent.AddOrUpdate(message.Subject, 1, (_, count) => count + 1);
            Bodies.Add(message.TextBody);
            return Guid.NewGuid().ToString();
        }
    }
}
