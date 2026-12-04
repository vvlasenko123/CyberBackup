using System.Diagnostics;
using Dapper;
using Domain.Calendar;
using Infrastructure;
using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Connection.Partial;
using Infrastructure.Database.Migrations;
using Infrastructure.Database.Migrations.Contracts;
using Infrastructure.Database.Options;
using Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

// Замеры производительности на настоящем PostgreSQL (EXTRA-PERF): схема из всех миграций проекта в отдельной
// схеме, данные — тысячи строк. Каждая проверка печатает замер «было/стало» или план запроса и падает,
// если запрос перестал использовать индекс или пачка снова превратилась в цикл запросов.
var connectionString = Environment.GetEnvironmentVariable("CYBERBACKUP_TEST_POSTGRES")
    ?? throw new InvalidOperationException("Set CYBERBACKUP_TEST_POSTGRES to a test PostgreSQL connection string.");
var schema = "perf_checks_" + Guid.NewGuid().ToString("N");
await using (var admin = new NpgsqlConnection(connectionString))
{
    await admin.ExecuteAsync($"CREATE SCHEMA {schema}");
}

try
{
    var builder = new NpgsqlConnectionStringBuilder(connectionString) { SearchPath = schema, CommandTimeout = 300 };
    var db = new PlanCapturingConnection(builder.ConnectionString);
    var services = new ServiceCollection();
    services.AddSingleton<IAsyncDbConnection>(db);
    services.AddInfrastructure();
    await using (var provider = services.BuildServiceProvider())
    {
        foreach (var migration in MigrationOrdering.Order(provider.GetServices<IDatabaseMigration>()))
        {
            await migration.MigrateUp(default);
        }
    }

    await NotificationChecks.RunAsync(db);
    ExportChecks.Run();
    await ImportChecks.RunAsync(db);
    await ListPagingChecks.RunAsync(db);
    await LaboratoryQueryChecks.RunAsync(db);
    await OptimizationChecks.RunAsync(db, builder.ConnectionString);
}
finally
{
    NpgsqlConnection.ClearAllPools();
    await using var admin = new NpgsqlConnection(connectionString);
    await admin.ExecuteAsync($"DROP SCHEMA IF EXISTS {schema} CASCADE");
}

/// <summary>
/// Общие помощники проверок
/// </summary>
static class Perf
{
    public static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Failed: " + message);
    }

    public static async Task<TimeSpan> Measure(Func<Task> action)
    {
        var watch = Stopwatch.StartNew();
        await action();
        return watch.Elapsed;
    }

    public static string Ms(TimeSpan value) => $"{value.TotalMilliseconds:F0} мс";

    /// <summary>
    /// Проверить, что запрос, текст которого содержит <paramref name="marker"/>, читается по индексу
    /// <paramref name="index"/>, и напечатать строку плана с ним
    /// </summary>
    public static void UsesIndex(IReadOnlyList<string> plans, string marker, string index, string name)
    {
        var plan = plans.FirstOrDefault(x => x.Contains(marker, StringComparison.Ordinal))
                   ?? throw new InvalidOperationException($"Failed: no plan captured for {name}");
        var line = plan.Split('\n').FirstOrDefault(x => x.Contains(index, StringComparison.Ordinal));
        Check(line is not null, $"{name} uses {index}. Plan:\n{plan}");
        Console.WriteLine($"  {name}: {line!.Trim()}");
    }

    /// <summary>Текст планов целиком — для отладки проверки</summary>
    public static void Dump(IReadOnlyList<string> plans) => Console.WriteLine(string.Join("\n---\n", plans));
}

/// <summary>
/// Уведомления: пачка одним INSERT против цикла запросов на получателя (событие администратора — все пользователи)
/// </summary>
static class NotificationChecks
{
    private const int Recipients = 3000;

    public static async Task RunAsync(IAsyncDbConnection db)
    {
        await db.ExecuteAsync("""
            INSERT INTO users (id, email, password, full_name, role, is_active, must_change_password, created_at, updated_at)
            SELECT gen_random_uuid(), 'n' || s || '@example.com', 'x', 'Пользователь ' || translate(s::text, '0123456789', 'абвгдежзик'), 0, true, false, now(), now()
            FROM generate_series(1, @Count) s;
            """, new { Count = Recipients }, default);
        var userIds = (await db.QueryAsync<Guid>("SELECT id FROM users ORDER BY email", null, default)).ToList();
        var repository = new NotificationRepository(db);
        var now = DateTimeOffset.UtcNow;
        var eventId = Guid.NewGuid();
        await db.ExecuteAsync("""
            INSERT INTO calendar_events (id, user_id, title, event_type, status, starts_at_utc, ends_at_utc,
                                         created_at_utc, updated_at_utc)
            VALUES (@Id, @User, 'Защита', 0, 0, now(), now() + interval '1 hour', now(), now());
            """, new { Id = eventId, User = userIds[0] }, default);

        List<NotificationModel> Batch(string title) => userIds
            .Select(x => new NotificationModel(UUIDNext.Uuid.NewSequential(), x, title == "loop" ? null : eventId, title,
                "Защита — 01.12.2026 10:00", false, now))
            .ToList();

        var loop = Batch("loop");
        var before = await Perf.Measure(async () =>
        {
            foreach (var notification in loop)
            {
                await repository.CreateAsync(notification, default);
            }
        });

        var batch = Batch("batch");
        var after = await Perf.Measure(() => repository.CreateManyAsync(batch, default));

        Perf.Check(await db.QueryFirstOrDefaultAsync<long>(
            "SELECT count(*) FROM notifications WHERE title = 'batch' AND calendar_event_id = @EventId AND NOT is_read",
            new { EventId = eventId }, default) == Recipients, "batch stores every notification once");
        Perf.Check(await db.QueryFirstOrDefaultAsync<long>(
            "SELECT count(DISTINCT user_id) FROM notifications WHERE title = 'batch'", null, default) == Recipients,
            "batch keeps recipients");
        Perf.Check(await db.QueryFirstOrDefaultAsync<long>(
            "SELECT count(*) FROM notifications WHERE title = 'loop' AND calendar_event_id IS NULL", null, default) == Recipients,
            "null calendar event ids round-trip");
        var sample = batch[Recipients / 2];
        var stored = (await repository.GetForUserAsync(sample.UserId, 50, default)).Single(x => x.Title == "batch");
        Perf.Check(stored.Id == sample.Id && stored.Message == sample.Message
                   && Math.Abs((stored.CreatedAtUtc - sample.CreatedAtUtc).TotalMilliseconds) < 1,
            "batch row matches the model");
        await repository.CreateManyAsync([], default);

        Perf.Check(after < before, "batch insert is faster than a query per recipient");
        Console.WriteLine($"Notifications x{Recipients}: loop {Perf.Ms(before)} ({Recipients} INSERT) -> batch {Perf.Ms(after)} " +
                          $"({(Recipients + NotificationRepository.BatchSize - 1) / NotificationRepository.BatchSize} INSERT)");
    }
}

/// <summary>
/// Выгрузка ведомости: прежняя модель ClosedXML с AdjustToContents против потоковой записи OpenXmlWriter
/// </summary>
static class ExportChecks
{
    private const int Rows = 20_000;

    public static void Run()
    {
        var rows = Enumerable.Range(0, Rows).Select(i => new Application.DTO.Laboratories.GradebookExportRowDto
        {
            FullName = $"Студентов Студент Студентович {i:D5}", GroupName = $"КБ-{i % 40:D2}", TotalPoints = i % 100
        }).ToList();

        var (beforeTime, beforeBytes, beforeSize) = Run(stream =>
        {
            using var workbook = new ClosedXML.Excel.XLWorkbook();
            var ws = workbook.Worksheets.Add("Ведомость");
            ws.Cell(1, 1).Value = "ФИО";
            ws.Cell(1, 2).Value = "Группа";
            ws.Cell(1, 3).Value = "Баллы";
            ws.Row(1).Style.Font.Bold = true;
            var row = 2;
            foreach (var r in rows)
            {
                ws.Cell(row, 1).Value = r.FullName;
                ws.Cell(row, 2).Value = r.GroupName;
                ws.Cell(row, 3).Value = r.TotalPoints;
                row++;
            }
            ws.Columns().AdjustToContents();
            workbook.SaveAs(stream);
        });
        var (afterTime, afterBytes, afterSize) = Run(stream =>
            Application.Abstractions.Services.Laboratories.GradebookExport.GradebookWorkbookWriter.Write(rows, stream));

        using (var check = new MemoryStream())
        {
            Application.Abstractions.Services.Laboratories.GradebookExport.GradebookWorkbookWriter.Write(rows, check);
            check.Position = 0;
            using var workbook = new ClosedXML.Excel.XLWorkbook(check);
            var sheet = workbook.Worksheet(1);
            Perf.Check(sheet.LastRowUsed()!.RowNumber() == Rows + 1, "streamed workbook keeps every row");
            Perf.Check(sheet.Cell(Rows + 1, 1).GetString() == rows[^1].FullName, "streamed workbook keeps values");
        }

        Perf.Check(afterBytes < beforeBytes, "streamed export allocates less than the ClosedXML model");
        Console.WriteLine($"Gradebook xlsx x{Rows}: ClosedXML {Perf.Ms(beforeTime)}, {beforeBytes / 1048576} MB allocated, " +
                          $"{beforeSize / 1024} KB -> OpenXmlWriter {Perf.Ms(afterTime)}, {afterBytes / 1048576} MB allocated, {afterSize / 1024} KB");
    }

    private static (TimeSpan Time, long Allocated, long Size) Run(Action<Stream> write)
    {
        using (var warmup = new MemoryStream()) write(warmup);
        GC.Collect();
        var allocated = GC.GetTotalAllocatedBytes(precise: true);
        var watch = Stopwatch.StartNew();
        using var stream = new MemoryStream();
        write(stream);
        return (watch.Elapsed, GC.GetTotalAllocatedBytes(precise: true) - allocated, stream.Length);
    }
}

/// <summary>
/// Массовый импорт: прежние 4 запроса на студента (проверка адреса, вставка, письмо, группа) против пачки
/// </summary>
static class ImportChecks
{
    private const int Students = 500;

    public static async Task RunAsync(IAsyncDbConnection db)
    {
        var protector = new Application.Abstractions.Services.Mail.EmailBodyProtector(Options.Create(
            new Application.Abstractions.Services.Mail.EmailOutboxOptions
            {
                BodyEncryptionKey = Convert.ToBase64String(new byte[32])
            }));
        var users = new UserRepository(db);
        var tokens = new UserActionTokenRepository(db, protector);
        var groups = new GroupRepository(db);
        var admin = Guid.NewGuid();
        var oldGroup = await groups.CreateGroupAsync("ИМПОРТ-СТАРЫЙ", default);
        var newGroup = await groups.CreateGroupAsync("ИМПОРТ-НОВЫЙ", default);

        var before = await Perf.Measure(async () =>
        {
            foreach (var model in Models("old", admin))
            {
                if (await users.ExistsByEmailAsync(model.Email.Value, default)) continue;
                await users.CreateUserAsync(model, default);
                await tokens.IssueEmailConfirmationAsync(model.Id, Token(), Mail(), default);
                await groups.AddStudentToGroupAsync(oldGroup, model.Id, default);
            }
        });

        // Два адреса уже заняты (в другом регистре) — их пачка пропускает
        var batch = Models("new", admin);
        await users.CreateUserAsync(Models("NEW", admin)[0], default);
        await users.CreateUserAsync(Models("NEW", admin)[1], default);
        IReadOnlyCollection<Guid>? created = null;
        var after = await Perf.Measure(async () =>
        {
            created = await users.CreateUsersAsync(batch, newGroup, default);
            await tokens.IssueEmailConfirmationsAsync(created!.Select(x =>
                new Domain.Auth.EmailConfirmationIssue(x, Token(), Mail())).ToList(), default);
        });

        Perf.Check(created!.Count == Students - 2, "batch skips addresses that are already taken, case-insensitive");
        Perf.Check(!created.Contains(batch[0].Id) && !created.Contains(batch[1].Id), "taken addresses are not created");
        Perf.Check(await db.QueryFirstOrDefaultAsync<long>("SELECT count(*) FROM user_groups WHERE group_id = @G",
            new { G = newGroup }, default) == Students - 2, "batch puts every created student into the group");
        Perf.Check(await db.QueryFirstOrDefaultAsync<long>(
            "SELECT count(*) FROM users WHERE email LIKE 'new%' AND created_by = @Admin AND must_change_password AND role = 0",
            new { Admin = admin }, default) == Students - 2, "batch keeps creator, role and first-login password change");
        Perf.Check(await db.QueryFirstOrDefaultAsync<long>("""
            SELECT count(*) FROM email_outbox o JOIN users u ON LOWER(u.email) = LOWER(o.recipient)
            WHERE u.email LIKE 'new%' AND o.html_body LIKE 'enc:v1:%' AND o.kind = 'email_confirmation'
            """, null, default) == Students - 2, "batch queues one encrypted confirmation per created student");
        Perf.Check(await users.CreateUsersAsync(Models("ghost", admin), Guid.NewGuid(), default) is null
                   && await db.QueryFirstOrDefaultAsync<long>("SELECT count(*) FROM users WHERE email LIKE 'ghost%'",
                       null, default) == 0, "missing group creates nobody");
        Perf.Check(after < before, "batch import is faster than four queries per student");
        Console.WriteLine($"Bulk import x{Students}: per student {Perf.Ms(before)} ({Students * 4}+ queries) -> " +
                          $"batch {Perf.Ms(after)} (2 statements + group check), bcrypt excluded");
    }

    private static List<Domain.User.UserModel> Models(string prefix, Guid admin) => Enumerable.Range(0, Students)
        .Select(i => new Domain.User.UserModel(UUIDNext.Uuid.NewSequential(),
            new Domain.User.ValueObjects.Email($"{prefix}{i:D4}@urfu.ru"),
            new Domain.User.ValueObjects.FullName($"Студент Импортов {Letters(i)}"), new Domain.User.ValueObjects.PasswordHash("hash"),
            Domain.User.Enums.UserRole.Student, true, true, admin, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
            null, null, null, null, null))
        .ToList();

    private static string Letters(int value) =>
        string.Concat(value.ToString("D4").Select(x => (char)('а' + (x - '0'))));

    private static Domain.Auth.NewUserToken Token()
    {
        var now = DateTimeOffset.UtcNow;
        return new Domain.Auth.NewUserToken(Guid.NewGuid(), Application.Abstractions.Services.Auth.AccountTokens.Create().Hash,
            now, now.AddHours(48));
    }

    private static Domain.Mail.OutboxEmail Mail()
    {
        var now = DateTimeOffset.UtcNow;
        return new Domain.Mail.OutboxEmail(Guid.NewGuid(), "email_confirmation", "Подтвердите адрес", "<p>html</p>",
            "text", now, now.AddHours(48));
    }
}

/// <summary>
/// Постраничные списки (EXTRA-PERF) на тысячах строк: границы страниц, поиск с экранированием, счётчики,
/// окно календаря и индексы, по которым читаются страницы
/// </summary>
static class ListPagingChecks
{
    public static async Task RunAsync(PlanCapturingConnection db)
    {
        await db.ExecuteAsync("""
            INSERT INTO users (id, email, password, full_name, role, is_active, must_change_password, created_at, updated_at)
            SELECT gen_random_uuid(), 'page' || s || '@example.com', 'x', 'Пагинов ' || translate(s::text, '0123456789', 'абвгдежзик'),
                   CASE WHEN s % 50 = 0 THEN 1 WHEN s % 500 = 0 THEN 2 ELSE 0 END, true, false,
                   now() - s * interval '1 minute', now()
            FROM generate_series(1, 6000) s;
            INSERT INTO users (id, email, password, full_name, role, is_active, must_change_password, created_at, updated_at)
            VALUES (gen_random_uuid(), 'under_score@example.com', 'x', 'Подчёркнутый', 0, true, false, now(), now()),
                   (gen_random_uuid(), 'rxs@example.com', 'x', 'Приманка', 0, true, false, now(), now());
            INSERT INTO groups (id, name, created_at)
            SELECT gen_random_uuid(), 'ПГ-' || lpad(s::text, 3, '0'), now() FROM generate_series(1, 300) s;
            INSERT INTO user_groups (user_id, group_id)
            SELECT u.id, g.id
            FROM (SELECT id, row_number() OVER (ORDER BY email) AS n FROM users WHERE email LIKE 'page%' AND role = 0) u
            JOIN (SELECT id, row_number() OVER (ORDER BY name) AS n FROM groups WHERE name LIKE 'ПГ-%') g
              ON g.n = u.n % 300 + 1
            WHERE u.n % 3 <> 0;
            INSERT INTO teacher_groups (teacher_id, group_id, added_at_utc)
            SELECT t.id, g.id, now()
            FROM (SELECT id, row_number() OVER (ORDER BY email) AS n FROM users WHERE email LIKE 'page%' AND role = 1) t
            JOIN (SELECT id, row_number() OVER (ORDER BY name) AS n FROM groups WHERE name LIKE 'ПГ-%') g
              ON g.n % 120 = t.n % 120;
            ANALYZE users; ANALYZE groups; ANALYZE user_groups; ANALYZE teacher_groups;
            """, null, default);

        var users = new UserRepository(db);
        var all = await users.GetAllAsync(default);
        var expected = all.OrderByDescending(x => (int)x.Role).ThenByDescending(x => x.CreatedAt).ThenBy(x => x.Id).ToList();
        var (page3, total) = await users.GetPageAsync(40, 20, null, default);
        Perf.Check(total == all.Count, "user page total equals the full list");
        Perf.Check(page3.Select(x => x.Id).SequenceEqual(expected.Skip(40).Take(20).Select(x => x.Id)),
            "user page 3 matches the old order (role desc, newest first)");
        var (underscore, underscoreTotal) = await users.GetPageAsync(0, 20,
            Application.DTO.PageQuery.LikePattern(Application.DTO.PageQuery.Search(" R_S ")), default);
        Perf.Check(underscoreTotal == 1 && underscore.Single().Email.Value == "under_score@example.com",
            "'_' in search is a literal character, not a wildcard");
        var (beyond, beyondTotal) = await users.GetPageAsync(100_000, 20, null, default);
        Perf.Check(beyond.Count == 0 && beyondTotal == all.Count, "page past the end is empty but keeps the total");

        var groups = new GroupRepository(db);
        var legacyGroups = await groups.GetGroupsAsync(default);
        var groupPage = await groups.GetGroupsPageAsync(new Application.DTO.PageQuery(2, 50), default);
        Perf.Check(groupPage.TotalCount == legacyGroups.Count, "group page total equals the full list");
        Perf.Check(groupPage.Items.Select(x => (x.Id, x.StudentCount, x.TeacherCount))
                .SequenceEqual(legacyGroups.Skip(50).Take(50).Select(x => (x.Id, x.StudentCount, x.TeacherCount))),
            "group page has the same order and member counts as the old list");
        var ungrouped = await groups.GetUngroupedStudentsAsync(default);
        var ungroupedPage = await groups.GetUngroupedStudentsPageAsync(new Application.DTO.PageQuery(3, 100), null, default);
        Perf.Check(ungroupedPage.TotalCount == ungrouped.Count
                   && ungroupedPage.Items.Select(x => x.UserId).SequenceEqual(ungrouped.Skip(200).Take(100).Select(x => x.UserId)),
            "ungrouped page matches the old list");

        var userPlans = await db.PlansOf(() => users.GetPageAsync(2000, 20, null, default));
        var groupPlans = await db.PlansOf(() => groups.GetGroupsPageAsync(new Application.DTO.PageQuery(3, 20), default));
        var ungroupedPlans = await db.PlansOf(() =>
            groups.GetUngroupedStudentsPageAsync(new Application.DTO.PageQuery(5, 20), null, default));
        Console.WriteLine($"List paging on {all.Count} users / {legacyGroups.Count} groups:");
        Perf.UsesIndex(userPlans, "ORDER BY role DESC, created_at DESC, id", "ix_users_role_created_at", "user page");
        Perf.UsesIndex(groupPlans, "ORDER BY name, id OFFSET", "ix_groups_name_id", "group page");
        Perf.UsesIndex(ungroupedPlans, "ORDER BY u.full_name, u.id", "ix_users_students_full_name", "ungrouped page");
        await QuestionAndCalendarChecks(db);
    }

    private static async Task QuestionAndCalendarChecks(PlanCapturingConnection db)
    {
        var student = await db.QueryFirstOrDefaultAsync<Guid>(
            "SELECT u.id FROM users u JOIN user_groups ug ON ug.user_id = u.id WHERE u.email LIKE 'page%' LIMIT 1", null, default);
        await db.ExecuteAsync("""
            INSERT INTO questions (id, student_id, laboratory_title, description, status, created_at_utc)
            SELECT gen_random_uuid(), CASE WHEN s % 200 = 0 THEN @Student ELSE
                       (SELECT id FROM users WHERE email = 'page' || (s % 5000 + 1) || '@example.com') END,
                   'Тема', 'Описание', 0, now() - s * interval '1 minute'
            FROM generate_series(1, 20000) s;
            INSERT INTO calendar_events (id, user_id, title, event_type, status, starts_at_utc, ends_at_utc,
                                         created_at_utc, updated_at_utc)
            SELECT gen_random_uuid(), (SELECT id FROM users WHERE role = 1 AND email LIKE 'page%' ORDER BY email
                                       OFFSET s % 100 LIMIT 1),
                   'Событие', 0, 0, timestamptz '2025-01-01' + s * interval '2 hours',
                   timestamptz '2025-01-01' + s * interval '2 hours' + interval '1 hour', now(), now()
            FROM generate_series(1, 20000) s;
            ANALYZE questions; ANALYZE calendar_events;
            """, new { Student = student }, default);

        var questions = new QuestionRepository(db);
        var legacy = await questions.GetMyQuestionsAsync(student, default);
        var page = await questions.GetMyQuestionsPageAsync(student, new Application.DTO.PageQuery(2, 30), default);
        Perf.Check(page.TotalCount == legacy.Count && page.Items.Select(x => x.Id).SequenceEqual(legacy.Skip(30).Take(30).Select(x => x.Id)),
            "question page matches the old list");

        var calendar = new CalendarEventRepository(db);
        var range = new Domain.Calendar.CalendarEventRange(new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero));
        var allEvents = await calendar.GetAllAsync(null, default);
        var window = await calendar.GetAllAsync(range, default);
        Perf.Check(window.Select(x => x.Id).SequenceEqual(allEvents
                .Where(x => x.EndsAtUtc >= range.From && x.StartsAtUtc < range.To).Select(x => x.Id)),
            "calendar window returns exactly the overlapping events");
        var teacher = await db.QueryFirstOrDefaultAsync<Guid>(
            "SELECT id FROM users WHERE role = 1 AND email LIKE 'page%' ORDER BY email LIMIT 1", null, default);
        var teacherAll = await calendar.GetTeacherEventsAsync(teacher, null, default);
        var teacherWindow = await calendar.GetTeacherEventsAsync(teacher, range, default);
        Perf.Check(teacherWindow.Select(x => x.Id).SequenceEqual(teacherAll
            .Where(x => x.EndsAtUtc >= range.From && x.StartsAtUtc < range.To).Select(x => x.Id)), "teacher window filters");
        var studentWindow = await calendar.GetStudentEventsAsync(student, range, default);
        Perf.Check(studentWindow.All(x => x.EndsAtUtc >= range.From && x.StartsAtUtc < range.To), "student window filters");

        var questionPlans = await db.PlansOf(() => questions.GetMyQuestionsPageAsync(student,
            new Application.DTO.PageQuery(3, 20), default));
        var calendarPlans = await db.PlansOf(() => calendar.GetAllAsync(range, default));
        Perf.UsesIndex(questionPlans, "ORDER BY created_at_utc DESC, id DESC", "ix_questions_student_created", "question page");
        Perf.UsesIndex(calendarPlans, "ends_at_utc >=", "ix_calendar_events_starts_at_utc", "calendar window");
        Console.WriteLine($"  calendar: {window.Count} of {allEvents.Count} events in the window instead of all");
    }
}

/// <summary>
/// Планы тяжёлых выборок лабораторных на объёме (EXTRA-PERF, пункт 8): списки работ студента и преподавателя,
/// очередь отчётов, прогресс, ведомость, уведомления. Данные: ~6000 студентов в 300 группах, 120 преподавателей,
/// 400 работ (часть только для групп), ~60000 отчётов, прогресс, 5000 уведомлений у одного пользователя
/// </summary>
static class LaboratoryQueryChecks
{
    public static async Task RunAsync(PlanCapturingConnection db)
    {
        await db.ExecuteAsync("""
            CREATE TABLE IF NOT EXISTS perf_teachers AS
                SELECT id, row_number() OVER (ORDER BY email) AS n FROM users WHERE role = 1 AND email LIKE 'page%';
            INSERT INTO laboratory_works (id, title, short_description, description, narrative, goal, difficulty, block,
                                          max_points, has_flag, is_published, sort_order, create_date_utc,
                                          created_by_teacher_id, restrict_to_groups)
            SELECT gen_random_uuid(), 'Работа ' || s, '', '', '', '', 1 + s % 3, 'Блок ' || (s % 8), 10, false,
                   s % 10 <> 0, s, now() - s * interval '1 hour',
                   (SELECT id FROM perf_teachers WHERE n = s % 120 + 1), s % 4 = 0
            FROM generate_series(1, 400) s;
            INSERT INTO laboratory_groups (laboratory_work_id, group_id)
            SELECT lw.id, tg.group_id FROM laboratory_works lw JOIN teacher_groups tg ON tg.teacher_id = lw.created_by_teacher_id
            WHERE lw.restrict_to_groups;
            INSERT INTO laboratory_reports (id, student_id, laboratory_work_id, status, current_version_number, points,
                                            allow_resubmit, create_date_utc)
            SELECT gen_random_uuid(), st.id, lw.id, (st.n / 40) % 5, 1,
                   CASE WHEN (st.n / 40) % 5 = 4 THEN 7 END, false, now() - (st.n % 500) * interval '1 hour'
            FROM (SELECT id, row_number() OVER (ORDER BY email) AS n FROM users WHERE role = 0 AND email LIKE 'page%') st
            JOIN (SELECT id, row_number() OVER (ORDER BY sort_order) AS n FROM laboratory_works WHERE title LIKE 'Работа %') lw
              ON (st.n + lw.n) % 40 = 0;
            INSERT INTO laboratory_progress (id, laboratory_work_id, student_id, status, started_at_utc, completed_at_utc)
            SELECT gen_random_uuid(), r.laboratory_work_id, r.student_id, CASE WHEN r.status = 4 THEN 2 ELSE 1 END,
                   r.create_date_utc, CASE WHEN r.status = 4 THEN r.create_date_utc END
            FROM laboratory_reports r;
            ANALYZE laboratory_works; ANALYZE laboratory_groups; ANALYZE laboratory_reports; ANALYZE laboratory_progress;
            """, null, default);

        var repository = new LaboratoryRepository(db);
        var student = await db.QueryFirstOrDefaultAsync<Guid>("""
            SELECT r.student_id FROM laboratory_reports r GROUP BY r.student_id ORDER BY count(*) DESC LIMIT 1
            """, null, default);
        var teacher = await db.QueryFirstOrDefaultAsync<Guid>("SELECT id FROM perf_teachers WHERE n = 1", null, default);
        // 5000 уведомлений у одного пользователя среди 50000
        var busyUser = await db.QueryFirstOrDefaultAsync<Guid>("SELECT id FROM users WHERE email = 'page7@example.com'", null, default);
        await db.ExecuteAsync("""
            INSERT INTO notifications (id, user_id, title, message, is_read, created_at_utc)
            SELECT gen_random_uuid(), CASE WHEN s % 10 = 0 THEN @Busy ELSE
                       (SELECT id FROM users WHERE email = 'page' || (s % 5000 + 1) || '@example.com') END,
                   'Т', 'С', s % 3 = 0, now() - s * interval '1 minute'
            FROM generate_series(1, 50000) s;
            ANALYZE notifications;
            """, new { Busy = busyUser }, default);

        var plans = new Dictionary<string, IReadOnlyList<string>>
        {
            ["student laboratories"] = await db.PlansOf(() => repository.GetStudentLaboratoriesAsync(student,
                new Application.DTO.Laboratories.GetLaboratoryListRequest { Page = 1, PageSize = 20 }, default)),
            ["teacher laboratories"] = await db.PlansOf(() => repository.GetTeacherLaboratoriesAsync(
                new Application.DTO.Laboratories.GetTeacherLaboratoryListRequest(), teacher, false, default)),
            ["report queue"] = await db.PlansOf(() => repository.GetTeacherReportsAsync(
                new Application.DTO.Laboratories.GetTeacherReportListRequest
                {
                    Status = Domain.Laboratories.Enums.LaboratoryReportStatus.Submitted, Page = 1, PageSize = 20
                }, teacher, false, default)),
            ["my progress"] = await db.PlansOf(() => repository.GetMyProgressAsync(student, default)),
            ["leaderboard"] = await db.PlansOf(() => repository.GetGroupLeaderboardAsync(student, default)),
            ["gradebook"] = await db.PlansOf(() => repository.GetTeacherGradebookAsync(
                new Application.DTO.Laboratories.GetTeacherGradebookRequest { Page = 3, PageSize = 20 }, teacher, false, default)),
            ["notifications"] = await db.PlansOf(() => new NotificationRepository(db).GetForUserAsync(busyUser, 50, default)),
        };

        Console.WriteLine("Laboratory queries on volume:");
        foreach (var (name, captured) in plans)
        {
            Perf.Check(captured.Count > 0, $"plan captured for {name}");
            var seqScans = captured.SelectMany(x => x.Split('\n'))
                .Where(x => x.Contains("Seq Scan on ", StringComparison.Ordinal))
                .Select(x => x.Trim()).ToList();
            Console.WriteLine($"  {name}: {captured.Count} statement(s), seq scans: " +
                              (seqScans.Count == 0 ? "none" : string.Join("; ", seqScans)));
            if (Environment.GetEnvironmentVariable("PERF_DUMP_PLANS") == "1") Perf.Dump(captured);
        }

        // Пункт 8: недостающие индексы, найденные по этим планам, — замер без них и с ними
        var notifications = new NotificationRepository(db);
        var queue = new Application.DTO.Laboratories.GetTeacherReportListRequest
        {
            Status = Domain.Laboratories.Enums.LaboratoryReportStatus.Submitted, Page = 1, PageSize = 20
        };
        async Task<(TimeSpan Notifications, TimeSpan Queue)> Measure()
        {
            var n = await Perf.Measure(async () =>
            {
                for (var i = 0; i < 50; i++) await notifications.GetForUserAsync(busyUser, 50, default);
            });
            var q = await Perf.Measure(async () =>
            {
                for (var i = 0; i < 50; i++) await repository.GetTeacherReportsAsync(queue, teacher, false, default);
            });
            return (n, q);
        }

        var migration = new Infrastructure.Migrations.AddNotificationAndReportQueueIndexes_202612030103(db);
        await migration.MigrateDown(default);
        await Measure();
        var before = await Measure();
        var beforeNotifications = await db.PlansOf(() => notifications.GetForUserAsync(busyUser, 50, default));
        await migration.MigrateUp(default);
        await db.ExecuteAsync("ANALYZE notifications; ANALYZE laboratory_reports;", null, default);
        await Measure();
        var after = await Measure();

        var notificationPlans = await db.PlansOf(() => notifications.GetForUserAsync(busyUser, 50, default));
        var queuePlans = await db.PlansOf(() => repository.GetTeacherReportsAsync(queue, teacher, false, default));
        Perf.Check(beforeNotifications.Single().Contains("Rows Removed by Filter", StringComparison.Ordinal),
            "without the index the latest notifications are filtered out of a scan over everybody's rows");
        Perf.UsesIndex(notificationPlans, "FROM notifications", "ix_notifications_user_created", "notifications");
        Perf.UsesIndex(queuePlans, "FROM laboratory_reports r", "ix_laboratory_reports_work_status", "report queue");
        Console.WriteLine($"  notifications x50: {Perf.Ms(before.Notifications)} -> {Perf.Ms(after.Notifications)}; " +
                          $"report queue x50: {Perf.Ms(before.Queue)} -> {Perf.Ms(after.Queue)}");
    }
}
