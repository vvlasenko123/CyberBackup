using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Laboratories;
using Application.DTO.Auth;
using Application.DTO.Laboratories;
using Dapper;
using Domain.User.Enums;
using Infrastructure;
using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;
using Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

// CB-19: лимит попыток сдачи флага на настоящем PostgreSQL. Схема создаётся всеми миграциями проекта
// в отдельной схеме, проверки идут через настоящие LaboratoryService и LaboratoryRepository.
// CB-18: миграция персональных флагов (up/down, старые работы остаются общими) и сдача своего и чужого флага.
var connectionString = Environment.GetEnvironmentVariable("CYBERBACKUP_TEST_POSTGRES")
    ?? throw new InvalidOperationException("Set CYBERBACKUP_TEST_POSTGRES to a test PostgreSQL connection string.");
var schema = "flag_checks_" + Guid.NewGuid().ToString("N");
await using var admin = new NpgsqlConnection(connectionString);
await admin.OpenAsync();
await admin.ExecuteAsync($"CREATE SCHEMA {schema}");
try
{
    var builder = new NpgsqlConnectionStringBuilder(connectionString) { SearchPath = schema, MaxPoolSize = 60 };
    var db = new TestConnection(builder.ConnectionString);

    var services = new ServiceCollection();
    services.AddSingleton<IAsyncDbConnection>(db);
    services.AddInfrastructure();
    await using var provider = services.BuildServiceProvider();
    var migrations = provider.GetServices<IDatabaseMigration>()
        .OrderBy(x => long.Parse(x.Id[(x.Id.LastIndexOf('_') + 1)..]))
        .ToList();
    var personalMigration = migrations.Single(x => x.Id == "AddPersonalFlags_202612011801");
    var personalAt = migrations.IndexOf(personalMigration);
    foreach (var migration in migrations.Take(personalAt))
        await migration.MigrateUp(default);

    // Работа, созданная до CB-18, — колонок режима ещё нет
    var hashes = new LaboratoryFlagHashService();
    // Автор работ ведёт группу студентов: работа «для всех групп» видна только так (L-22)
    Guid? labOwnerId = null;
    var legacyLab = await CreateLab("Legacy", "NEO{legacy}");
    foreach (var migration in migrations.Skip(personalAt))
        await migration.MigrateUp(default);
    var legacy = await db.QueryFirstOrDefaultAsync<(int Mode, string? Template, string? Secret)>(
        "SELECT flag_mode, flag_template, flag_secret_encrypted FROM laboratory_works WHERE id = @Id",
        new { Id = legacyLab }, default);
    Check(legacy == (0, null, null), "existing laboratory stays static after the personal flag migration");
    await personalMigration.MigrateDown(default);
    Check(!await ColumnExists("laboratory_works", "flag_mode") && !await ColumnExists("laboratory_flag_attempts", "foreign_flag_owner_id"),
        "personal flag migration rolls back");
    Check(await db.QueryFirstOrDefaultAsync<string>(
            "SELECT expected_flag_hash FROM laboratory_works WHERE id = @Id", new { Id = legacyLab }, default)
        == hashes.HashFlag("NEO{legacy}"), "rollback keeps the static flag");
    await personalMigration.MigrateUp(default);
    await personalMigration.MigrateUp(default);
    Check(await ColumnExists("laboratory_works", "flag_mode") && await ColumnExists("laboratory_flag_attempts", "foreign_flag_owner_id"),
        "personal flag migration is re-runnable");
    var badMode = false;
    try
    {
        await db.ExecuteAsync("UPDATE laboratory_works SET flag_mode = 5 WHERE id = @Id", new { Id = legacyLab }, default);
    }
    catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.CheckViolation)
    {
        badMode = true;
    }
    Check(badMode, "flag_mode accepts only static and personal");
    var indexMigration = migrations.Single(x => x.Id == "AddFlagAttemptWindowIndex_202611301901");
    await indexMigration.MigrateDown(default);
    Check(!await IndexExists(), "index migration rolls back");
    await indexMigration.MigrateUp(default);
    await indexMigration.MigrateUp(default);
    Check(await IndexExists(), "index migration is re-runnable");

    var now = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
    var studentA = await CreateUser("a@example.com", UserRole.Student);
    var studentB = await CreateUser("b@example.com", UserRole.Student);
    labOwnerId = await CreateUser("owner@example.com", UserRole.Teacher);
    var group = Guid.NewGuid();
    await db.ExecuteAsync("INSERT INTO groups (id, name, created_at) VALUES (@Id, 'ИБ-1', now())", new { Id = group }, default);
    await db.ExecuteAsync("INSERT INTO teacher_groups (teacher_id, group_id, added_at_utc) VALUES (@T, @G, now())",
        new { T = labOwnerId, G = group }, default);
    foreach (var member in new[] { studentA, studentB })
        await db.ExecuteAsync("INSERT INTO user_groups (user_id, group_id) VALUES (@U, @G)", new { U = member, G = group }, default);
    var lab1 = await CreateLab("Lab 1", "NEO{one}");
    var lab2 = await CreateLab("Lab 2", "NEO{two}");
    var time = new ManualTime(now);
    var limiter = new FlagAttemptLimiter(Options.Create(new FlagAttemptOptions()), time);
    var repository = new LaboratoryRepository(db);
    var personalFlags = new PersonalFlagService(Options.Create(new PersonalFlagOptions()));

    LaboratoryService ServiceFor(Guid userId) => new(repository, null!, hashes, new FixedUser(userId), null!, null!, null!, null!,
        new LaboratoryFlagVerifier(repository, hashes), limiter, personalFlags);

    async Task<(int Accepted, int Limited)> Parallel(Guid student, Guid lab, IEnumerable<string> flags)
    {
        var service = ServiceFor(student);
        var outcomes = await Task.WhenAll(flags.Select(async flag =>
        {
            try
            {
                await service.SubmitFlagAsync(lab, new SubmitLaboratoryFlagRequest { Flag = flag }, default);
                return true;
            }
            catch (FlagAttemptsExceededException)
            {
                return false;
            }
        }));
        return (outcomes.Count(x => x), outcomes.Count(x => !x));
    }

    // 30 одновременных неверных флагов: записано ровно 10, остальные получили отказ
    var burst = await Parallel(studentA, lab1, Enumerable.Repeat("NEO{wrong}", 30));
    Check(burst == (10, 20), $"30 parallel wrong flags: 10 accepted, 20 limited (got {burst})");
    Check(await Failed(studentA, lab1) == 10, "exactly 10 wrong attempts stored after the burst");

    var locked = await ServiceFor(studentA).GetStudentLaboratoryDetailsAsync(lab1, default);
    // Реальные часы: между серией попыток и чтением деталей под нагрузкой проходит до нескольких секунд.
    Check(locked.FlagAttempts is { IsLocked: true, RemainingAttempts: 0, RetryAfterSeconds: >= 890 and <= 900 },
        $"details report the lock and retry time (got {locked.FlagAttempts?.RetryAfterSeconds})");

    var rightWhileLocked = await Parallel(studentA, lab1, ["NEO{one}"]);
    Check(rightWhileLocked == (0, 1), "right flag is rejected while locked");
    Check(await Correct(studentA, lab1) == 0, "rejected right flag is not stored");

    // Другой студент и другая работа не затронуты
    var other = await ServiceFor(studentB).SubmitFlagAsync(lab1, new SubmitLaboratoryFlagRequest { Flag = "NEO{x}" }, default);
    Check(other.RemainingAttempts == 9, "another student keeps own counter");
    var otherLab = await ServiceFor(studentA).SubmitFlagAsync(lab2, new SubmitLaboratoryFlagRequest { Flag = "NEO{x}" }, default);
    Check(otherLab.RemainingAttempts == 9, "another laboratory keeps own counter");

    // Смешанная пачка у границы: 9 неверных, затем 6 неверных и 1 верный одновременно —
    // до верного флага неверных в окне никогда не больше 10. Если верный флаг выиграл гонку, следующие
    // неверные по политике уже не ограничиваются, поэтому считаем только записанные до него. Порядок записи
    // задаёт advisory-блокировка, а xid транзакции выдаётся на первой записи уже под ней — сравниваем по xmin
    for (var i = 0; i < 8; i++)
        await ServiceFor(studentB).SubmitFlagAsync(lab1, new SubmitLaboratoryFlagRequest { Flag = "NEO{x}" }, default);
    await Parallel(studentB, lab1, [.. Enumerable.Repeat("NEO{x}", 6), "NEO{one}"]);
    var failedBeforeSolved = await db.QueryFirstOrDefaultAsync<int>("""
        SELECT COUNT(*)::int
        FROM laboratory_flag_attempts wrong
        WHERE wrong.student_id = @S AND wrong.laboratory_work_id = @L AND NOT wrong.is_correct
          AND NOT EXISTS (
              SELECT 1 FROM laboratory_flag_attempts solved
              WHERE solved.student_id = @S AND solved.laboratory_work_id = @L AND solved.is_correct
                AND solved.xmin::text::bigint < wrong.xmin::text::bigint)
        """, new { S = studentB, L = lab1 }, default);
    Check(failedBeforeSolved <= 10, $"mixed parallel batch never stores more than 10 wrong flags before the right one (got {failedBeforeSolved})");

    // Скользящее окно: через 15 минут попытки возвращаются, верный флаг принимается
    time.Advance(TimeSpan.FromMinutes(15));
    var accepted = await ServiceFor(studentA).SubmitFlagAsync(lab1, new SubmitLaboratoryFlagRequest { Flag = " NEO{one} " }, default);
    Check(accepted is { IsCorrect: true, EarnedPoints: 10, RemainingAttempts: null }, "right flag accepted after the window");
    var status = await db.QueryFirstOrDefaultAsync<int>(
        "SELECT status FROM laboratory_progress WHERE student_id = @S AND laboratory_work_id = @L",
        new { S = studentA, L = lab1 }, default);
    Check(status == (int)Domain.Laboratories.Enums.StudentLaboratoryStatus.Accepted, "progress completed by the right flag");

    // После верного флага попытки не ограничиваются
    var afterSolved = await Parallel(studentA, lab1, Enumerable.Repeat("NEO{wrong}", 15));
    Check(afterSolved == (15, 0), "attempts after the right flag are not limited");
    var solvedDetails = await ServiceFor(studentA).GetStudentLaboratoryDetailsAsync(lab1, default);
    Check(solvedDetails.FlagAttempts is { IsLocked: false, RemainingAttempts: null }, "details show no limit after solving");

    // Окно и сдан ли флаг читаются по индексам
    await using (var connection = await db.CreateConnectionAsync(default))
    {
        await connection.ExecuteAsync("SET enable_seqscan = off");
        var plan = string.Join('\n', await connection.QueryAsync<string>("""
            EXPLAIN SELECT create_date_utc FROM laboratory_flag_attempts
            WHERE student_id = @S AND laboratory_work_id = @L AND NOT is_correct AND create_date_utc > @Since
            ORDER BY create_date_utc DESC LIMIT 10
            """, new { S = studentA, L = lab1, Since = now }));
        Check(plan.Contains("ix_laboratory_flag_attempts_failed_student_work_date"), "window query uses the partial index");
    }

    // CB-18: персональные флаги на настоящей базе
    var personalKeys = new PersonalFlagService(Options.Create(new PersonalFlagOptions
    {
        StandKeySecret = Convert.ToBase64String(Enumerable.Range(0, 32).Select(x => (byte)x).ToArray()),
        SecretEncryptionKey = Convert.ToBase64String(Enumerable.Range(32, 32).Select(x => (byte)x).ToArray())
    }));
    var notifications = new NotificationRepository(db);
    var verifier = new LaboratoryFlagModeVerifier(
        new LaboratoryFlagVerifier(repository, hashes),
        new PersonalLaboratoryFlagVerifier(repository, personalKeys));
    LaboratoryService PersonalServiceFor(Guid userId, UserRole role) => new(repository, null!, hashes,
        new FixedUser(userId, role), new NoPush(), notifications, null!, null!, verifier, limiter, personalKeys);

    var author = await CreateUser("author@example.com", UserRole.Teacher);
    var otherTeacher = await CreateUser("other@example.com", UserRole.Teacher);
    var studentC = await CreateUser("c@example.com", UserRole.Student);
    await db.ExecuteAsync("INSERT INTO user_groups (user_id, group_id) VALUES (@U, @G)", new { U = studentC, G = group }, default);
    await db.ExecuteAsync("INSERT INTO teacher_groups (teacher_id, group_id, added_at_utc) VALUES (@T, @G, now())",
        new { T = author, G = group }, default);

    var created = await PersonalServiceFor(author, UserRole.Teacher).CreateLaboratoryAsync(new CreateLaboratoryRequest
    {
        Title = "Personal",
        Description = "Описание",
        Block = "Блок",
        Difficulty = Domain.Laboratories.Enums.LaboratoryDifficulty.Easy,
        MaxPoints = 10,
        HasFlag = true,
        FlagMode = Domain.Laboratories.Enums.LaboratoryFlagMode.Personal,
        FlagTemplate = "NEO{%s}"
    }, default);
    var personalLab = created.Id;
    await db.ExecuteAsync("""
        UPDATE laboratory_works SET is_published = true, restrict_to_groups = true WHERE id = @L;
        INSERT INTO laboratory_groups (laboratory_work_id, group_id) VALUES (@L, @G);
        """, new { L = personalLab, G = group }, default);
    var stored = await db.QueryFirstOrDefaultAsync<string>(
        "SELECT flag_secret_encrypted FROM laboratory_works WHERE id = @L", new { L = personalLab }, default);
    var secret = (await PersonalServiceFor(author, UserRole.Teacher).GetFlagSecretAsync(personalLab, default)).Secret;
    Check(stored is not null && stored.StartsWith("v1:") && !stored.Contains(secret), "lab secret is stored encrypted");

    string FlagOf(Guid student) => PersonalFlagFormula.ExpectedFlag("NEO{%s}", secret, personalKeys.StandKey(personalLab, student));

    var detailsA = await PersonalServiceFor(studentA, UserRole.Student).GetStudentLaboratoryDetailsAsync(personalLab, default);
    var detailsB = await PersonalServiceFor(studentB, UserRole.Student).GetStudentLaboratoryDetailsAsync(personalLab, default);
    Check(detailsA.StandKey == personalKeys.StandKey(personalLab, studentA) && detailsA.StandKey != detailsB.StandKey,
        "students get own stand keys");

    var own = await PersonalServiceFor(studentA, UserRole.Student).SubmitFlagAsync(
        personalLab, new SubmitLaboratoryFlagRequest { Flag = FlagOf(studentA) }, default);
    Check(own.IsCorrect, "own personal flag is accepted");

    var neighbour = await PersonalServiceFor(studentB, UserRole.Student).SubmitFlagAsync(
        personalLab, new SubmitLaboratoryFlagRequest { Flag = FlagOf(studentA) }, default);
    Check(!neighbour.IsCorrect && neighbour.RemainingAttempts == 9, "neighbour flag is rejected as a regular wrong attempt");
    var owner = await db.QueryFirstOrDefaultAsync<Guid?>(
        "SELECT foreign_flag_owner_id FROM laboratory_flag_attempts WHERE student_id = @S AND laboratory_work_id = @L",
        new { S = studentB, L = personalLab }, default);
    Check(owner == studentA, "foreign flag owner is stored");

    // Студент C работу не открывал, но состоит в группе — его флаг тоже распознаётся
    time.Advance(TimeSpan.FromSeconds(1));
    await PersonalServiceFor(studentB, UserRole.Student).SubmitFlagAsync(
        personalLab, new SubmitLaboratoryFlagRequest { Flag = FlagOf(studentC) }, default);
    var foreignPage = await PersonalServiceFor(author, UserRole.Teacher).GetForeignFlagAttemptsAsync(
        personalLab, new GetForeignFlagAttemptsRequest(), default);
    Check(foreignPage.TotalCount == 2 && foreignPage.Items.First().OwnerId == studentC
          && foreignPage.Items.All(x => x.StudentId == studentB && x.StudentGroupName == "ИБ-1"),
        "author sees foreign flag attempts, newest first, with group");
    var notified = await db.QueryFirstOrDefaultAsync<int>(
        "SELECT COUNT(*)::int FROM notifications WHERE user_id = @T", new { T = author }, default);
    Check(notified == 2, "author is notified about each foreign flag");

    var hiddenFromOther = false;
    try
    {
        await PersonalServiceFor(otherTeacher, UserRole.Teacher).GetFlagSecretAsync(personalLab, default);
    }
    catch (LaboratoryException error) when (error.Code == "laboratory.not_found")
    {
        hiddenFromOther = true;
    }
    Check(hiddenFromOther, "another teacher cannot read the lab secret");

    var regenerated = await PersonalServiceFor(author, UserRole.Teacher).RegenerateFlagSecretAsync(personalLab, default);
    var oldFlagC = FlagOf(studentC);
    secret = regenerated.Secret;
    Check(FlagOf(studentC) != oldFlagC, "regenerated secret changes student flags");
    var staleC = await PersonalServiceFor(studentC, UserRole.Student).SubmitFlagAsync(
        personalLab, new SubmitLaboratoryFlagRequest { Flag = oldFlagC }, default);
    var freshC = await PersonalServiceFor(studentC, UserRole.Student).SubmitFlagAsync(
        personalLab, new SubmitLaboratoryFlagRequest { Flag = FlagOf(studentC) }, default);
    Check(!staleC.IsCorrect && freshC.IsCorrect, "old flag stops working after regeneration, new one works");

    // Старая работа по-прежнему проверяется общим хэшем
    await db.ExecuteAsync("UPDATE laboratory_works SET is_published = true, created_by_teacher_id = @Owner WHERE id = @Id",
        new { Id = legacyLab, Owner = author }, default);
    var legacyAccepted = await PersonalServiceFor(studentC, UserRole.Student).SubmitFlagAsync(
        legacyLab, new SubmitLaboratoryFlagRequest { Flag = "NEO{legacy}" }, default);
    Check(legacyAccepted.IsCorrect, "legacy static laboratory accepts its shared flag");

    await using (var connection = await db.CreateConnectionAsync(default))
    {
        await connection.ExecuteAsync("SET enable_seqscan = off");
        var plan = string.Join('\n', await connection.QueryAsync<string>("""
            EXPLAIN SELECT id FROM laboratory_flag_attempts
            WHERE laboratory_work_id = @L AND foreign_flag_owner_id IS NOT NULL
            ORDER BY create_date_utc DESC LIMIT 20
            """, new { L = personalLab }));
        Check(plan.Contains("ix_laboratory_flag_attempts_foreign_work_date"), "foreign flag list uses the partial index");
    }

    Console.WriteLine("Passed: personal flags — migration up/down keeps old labs static, own flag, neighbour flag marked, group member detected, notifications, secret access, regeneration, index plan.");
    Console.WriteLine("Passed: flag attempt limit — parallel burst, lock, independence, sliding window, unlimited after solving, migration up/down, index plan.");

    async Task<bool> ColumnExists(string table, string column) => await db.QueryFirstOrDefaultAsync<bool>(
        "SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = @T AND column_name = @C)",
        new { T = table, C = column }, default);

    async Task<bool> IndexExists() => await db.QueryFirstOrDefaultAsync<bool>(
        "SELECT EXISTS (SELECT 1 FROM pg_indexes WHERE schemaname = current_schema() AND indexname = 'ix_laboratory_flag_attempts_failed_student_work_date')",
        null, default);

    async Task<Guid> CreateUser(string email, UserRole role)
    {
        var id = Guid.NewGuid();
        await db.ExecuteAsync("""
            INSERT INTO users (id, email, password, full_name, role, is_active, must_change_password, created_at, updated_at)
            VALUES (@Id, @Email, 'hash', 'Test User', @Role, true, false, now(), now())
            """, new { Id = id, Email = email, Role = (int)role }, default);
        return id;
    }

    async Task<Guid> CreateLab(string title, string flag)
    {
        var id = Guid.NewGuid();
        await db.ExecuteAsync("""
            INSERT INTO laboratory_works (id, title, short_description, description, narrative, goal, difficulty, block,
                max_points, has_flag, expected_flag_hash, is_published, sort_order, create_date_utc, created_by_teacher_id)
            VALUES (@Id, @Title, '', 'Описание', '', '', 1, 'Блок', 10, true, @Hash, true, 1, now(), @Owner)
            """, new { Id = id, Title = title, Hash = hashes.HashFlag(flag), Owner = labOwnerId }, default);
        return id;
    }

    async Task<int> Failed(Guid student, Guid lab) => await db.QueryFirstOrDefaultAsync<int>(
        "SELECT COUNT(*)::int FROM laboratory_flag_attempts WHERE student_id = @S AND laboratory_work_id = @L AND NOT is_correct",
        new { S = student, L = lab }, default);

    async Task<int> Correct(Guid student, Guid lab) => await db.QueryFirstOrDefaultAsync<int>(
        "SELECT COUNT(*)::int FROM laboratory_flag_attempts WHERE student_id = @S AND laboratory_work_id = @L AND is_correct",
        new { S = student, L = lab }, default);
}
finally
{
    NpgsqlConnection.ClearAllPools();
    await admin.ExecuteAsync($"DROP SCHEMA {schema} CASCADE");
}

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("Failed: " + message);
}

sealed class FixedUser(Guid userId, UserRole role = UserRole.Student) : IJwtService
{
    public GeneratedAccessTokenDto GenerateAccessToken(TokenUserDataDto userData) => throw new NotSupportedException();

    public CurrentTokenUserDto GetCurrentUser() => new(userId, role);
}

sealed class NoPush : Application.Abstractions.Services.Calendar.Contracts.INotificationPushService
{
    public Task SendToUserAsync(Guid userId, Application.DTO.Calendar.NotificationMessageDto notification, CancellationToken cancellationToken)
        => Task.CompletedTask;
}

sealed class ManualTime(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

sealed class TestConnection(string connectionString) : IAsyncDbConnection
{
    public async Task<NpgsqlConnection> CreateConnectionAsync(CancellationToken token)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(token);
        return connection;
    }
    public async Task<int> ExecuteAsync(string sql, object? param, CancellationToken cancellationToken)
    {
        await using var connection = await CreateConnectionAsync(cancellationToken);
        return await connection.ExecuteAsync(new CommandDefinition(sql, param, cancellationToken: cancellationToken));
    }
    public async Task<IReadOnlyCollection<T>> QueryAsync<T>(string sql, object? param, CancellationToken cancellationToken)
    {
        await using var connection = await CreateConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<T>(new CommandDefinition(sql, param, cancellationToken: cancellationToken))).ToList();
    }
    public async Task<T?> QueryFirstOrDefaultAsync<T>(string sql, object? param, CancellationToken cancellationToken)
    {
        await using var connection = await CreateConnectionAsync(cancellationToken);
        return await connection.QueryFirstOrDefaultAsync<T>(new CommandDefinition(sql, param, cancellationToken: cancellationToken));
    }
}
