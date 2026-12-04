using Application.DTO.Analytics;
using Application.DTO.Laboratories;
using Dapper;
using Domain.User.Enums;
using Infrastructure;
using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;
using Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

// Ведомость и аналитика преподавателя на настоящем PostgreSQL. Схема создаётся всеми миграциями проекта
// в отдельной схеме, проверки идут через настоящие репозитории.
var connectionString = Environment.GetEnvironmentVariable("CYBERBACKUP_TEST_POSTGRES")
    ?? throw new InvalidOperationException("Set CYBERBACKUP_TEST_POSTGRES to a test PostgreSQL connection string.");
var schema = "analytics_checks_" + Guid.NewGuid().ToString("N");
await using var admin = new NpgsqlConnection(connectionString);
await admin.OpenAsync();
await admin.ExecuteAsync($"CREATE SCHEMA {schema}");
try
{
    var builder = new NpgsqlConnectionStringBuilder(connectionString) { SearchPath = schema, CommandTimeout = 300 };
    var db = new TestConnection(builder.ConnectionString);

    var services = new ServiceCollection();
    services.AddSingleton<IAsyncDbConnection>(db);
    services.AddInfrastructure();
    await using var provider = services.BuildServiceProvider();
    var migrations = provider.GetServices<IDatabaseMigration>()
        .OrderBy(x => long.Parse(x.Id[(x.Id.LastIndexOf('_') + 1)..]))
        .ToList();
    foreach (var migration in migrations)
        await migration.MigrateUp(default);

    var laboratories = new LaboratoryRepository(db);
    var userCounter = 0;

    // EXTRA: обновление строки ведомости студента за пределами первой страницы (100 строк)
    // раньше перечитывало только первую страницу и отвечало ложным 404
    var teacher = await CreateUser(UserRole.Teacher, "Преподаватель");
    var bigGroup = await CreateGroup("БИБ-01", teacher);
    for (var i = 0; i < 105; i++)
        await AddStudent(bigGroup, $"Студент {i:D3}");
    var lastStudent = await AddStudent(bigGroup, "Яковлев Яков");
    var updated = await laboratories.UpdateGradebookAsync(teacher, lastStudent,
        new UpdateTeacherGradebookRequest { LessonsAttended = 7, TotalLessons = 10, IsExamAllowed = true },
        includeAll: false, default);
    Check(updated.StudentId == lastStudent, "gradebook update returns the row of a student outside the first page");
    Check(updated is { LessonsAttended: 7, TotalLessons: 10, AttendancePercent: 70m, IsExamAllowed: true },
        "gradebook update returns the saved attendance");

    var stranger = await CreateUser(UserRole.Teacher, "Чужой преподаватель");
    var foreign = await Throws(() => laboratories.UpdateGradebookAsync(stranger, lastStudent,
        new UpdateTeacherGradebookRequest { LessonsAttended = 1, TotalLessons = 2 }, includeAll: false, default));
    Check(foreign, "teacher of another group still cannot update the row");

    Console.WriteLine("Passed: gradebook update outside the first page.");

    // CB-22: миграция индекса аналитики откатывается и повторяется
    var indexMigration = migrations.Single(x => x.Id == "AddGroupAnalyticsIndexes_202612012201");
    await indexMigration.MigrateDown(default);
    Check(!await IndexExists("ix_user_groups_group_id_user_id")
          && !await IndexExists("ix_student_gradebook_records_student_attendance"), "analytics index migration rolls back");
    await indexMigration.MigrateUp(default);
    await indexMigration.MigrateUp(default);
    Check(await IndexExists("ix_user_groups_group_id_user_id")
          && await IndexExists("ix_student_gradebook_records_student_attendance"), "analytics index migration is re-runnable");

    // CB-22: планы запросов аналитики на объёме, близком к реальному (200 групп × 30 студентов, 20 работ,
    // ~84 тыс. отчётов, ~105 тыс. версий, ~240 тыс. попыток флага): выборка одной группы идёт по индексам
    var analyticsGroup = await SeedVolumeAsync(teacher);
    var parameters = GroupAnalyticsSql.Parameters(analyticsGroup,
        new AnalyticsPeriod(new DateOnly(2026, 9, 1), new DateOnly(2026, 11, 30)), teacher, includeAll: false);
    var expectedIndexes = new (string Name, string Sql, string[] Indexes)[]
    {
        ("summary", GroupAnalyticsSql.Summary, [
            "teacher_groups_pkey", "ix_user_groups_group_id_user_id",
            "ux_laboratory_reports_student_id_laboratory_work_id", "ix_student_gradebook_records_student_attendance"]),
        ("distribution", GroupAnalyticsSql.Distribution, [
            "ix_user_groups_group_id_user_id", "ux_laboratory_reports_student_id_laboratory_work_id"]),
        ("weekly", GroupAnalyticsSql.Weekly, [
            "ix_user_groups_group_id_user_id", "ux_laboratory_reports_student_id_laboratory_work_id",
            "ux_laboratory_report_versions_report_id_version_number", "ix_laboratory_flag_attempts_correct_student_work"]),
        ("laboratories", GroupAnalyticsSql.Laboratories, [
            "ix_user_groups_group_id_user_id", "ux_laboratory_reports_student_id_laboratory_work_id",
            "ux_laboratory_report_versions_report_id_version_number",
            "ix_laboratory_flag_attempts_student_id_laboratory_work_id",
            "ix_student_laboratory_hints_student_id_laboratory_work_id"])
    };
    var bigTables = new[] { "user_groups", "laboratory_reports", "laboratory_report_versions",
        "laboratory_flag_attempts", "student_laboratory_hints", "student_gradebook_records" };
    await using (var connection = await db.CreateConnectionAsync(default))
    {
        var problems = new List<string>();
        foreach (var (name, sql, indexes) in expectedIndexes)
        {
            var plan = string.Join('\n', await connection.QueryAsync<string>("EXPLAIN " + sql, parameters));
            problems.AddRange(indexes.Where(index => !plan.Contains(index)).Select(index => $"{name}: no {index}"));
            problems.AddRange(bigTables.Where(table => plan.Contains($"Seq Scan on {table}"))
                .Select(table => $"{name}: seq scan on {table}"));
            if (Environment.GetEnvironmentVariable("ANALYTICS_PRINT_PLANS") == "1")
                Console.WriteLine($"--- {name}\n{plan}");
        }
        Check(problems.Count == 0, "analytics query plans use indexes: " + string.Join("; ", problems));
    }

    var analyticsRepository = new GroupAnalyticsRepository(db);
    var period = new AnalyticsPeriod(new DateOnly(2026, 9, 1), new DateOnly(2026, 11, 30));
    await analyticsRepository.GetGroupAnalyticsAsync(analyticsGroup, period, teacher, false, default);
    var stopwatch = System.Diagnostics.Stopwatch.StartNew();
    var analytics = await analyticsRepository.GetGroupAnalyticsAsync(analyticsGroup, period, teacher, false, default);
    Console.WriteLine($"Analytics of one group on volume data (warm): {stopwatch.ElapsedMilliseconds} ms, one round trip.");
    await using (var connection = await db.CreateConnectionAsync(default))
    {
        foreach (var (name, sql, _) in expectedIndexes)
        {
            var plan = await connection.QueryAsync<string>("EXPLAIN (ANALYZE, TIMING OFF) " + sql, parameters);
            Console.WriteLine($"  {name}: {string.Join(", ", plan.Where(x => x.Contains("Time:")).Select(x => x.Trim()))}");
        }
    }
    Check(analytics is { Summary.StudentCount: 30, Summary.LaboratoryCount: 20 } && analytics.Weekly.Count == 14
          && analytics.Laboratories.Count == 20, "analytics of the volume group is complete");

    Console.WriteLine("Passed: analytics index migration up/down, query plans use indexes on volume data.");

    async Task<bool> IndexExists(string name) => await db.QueryFirstOrDefaultAsync<bool>(
        "SELECT EXISTS (SELECT 1 FROM pg_indexes WHERE schemaname = current_schema() AND indexname = @Name)",
        new { Name = name }, default);

    async Task<Guid> SeedVolumeAsync(Guid owner)
    {
        // Детерминированный объём через generate_series: группа g, студент s, работа l
        await db.ExecuteAsync("""
            CREATE TEMP TABLE IF NOT EXISTS vol_groups AS
                SELECT g, gen_random_uuid() AS id FROM generate_series(1, 200) g;
            INSERT INTO groups (id, name, created_at) SELECT id, 'VOL-' || g, now() FROM vol_groups;
            INSERT INTO teacher_groups (teacher_id, group_id, added_at_utc) SELECT @Owner, id, now() FROM vol_groups;

            CREATE TEMP TABLE vol_students AS
                SELECT vg.id AS group_id, s, gen_random_uuid() AS id
                FROM vol_groups vg CROSS JOIN generate_series(1, 30) s;
            INSERT INTO users (id, email, password, full_name, role, is_active, must_change_password, created_at, updated_at)
                SELECT id, id || '@vol.example.com', 'x', 'Студент ' || s, 0, true, false, now(), now() FROM vol_students;
            INSERT INTO user_groups (user_id, group_id) SELECT id, group_id FROM vol_students;
            INSERT INTO student_gradebook_records (id, student_id, group_id, attendance_percent, lessons_attended,
                                                   total_lessons, is_exam_allowed, has_automatic_grade, update_date_utc)
                SELECT gen_random_uuid(), id, group_id, 50, s % 10, 10, s % 2 = 0, false, now() FROM vol_students;

            CREATE TEMP TABLE vol_labs AS SELECT l, gen_random_uuid() AS id FROM generate_series(1, 20) l;
            INSERT INTO laboratory_works (id, title, short_description, description, narrative, goal, difficulty, block,
                                          max_points, has_flag, is_published, sort_order, create_date_utc,
                                          created_by_teacher_id)
                SELECT id, 'Работа ' || l, '', '', '', '', 1, 'Блок', 10, true, true, l, now(), @Owner FROM vol_labs;
            INSERT INTO laboratory_hints (id, laboratory_work_id, order_number, text, penalty_points, create_date_utc)
                SELECT gen_random_uuid(), id, 1, 'Подсказка', 1, now() FROM vol_labs;

            CREATE TEMP TABLE vol_reports AS
                SELECT gen_random_uuid() AS id, st.id AS student_id, vl.id AS lab_id, 1 + (st.s + vl.l) % 4 AS status,
                       timestamptz '2026-09-01' + ((st.s * 7 + vl.l * 3) % 90) * interval '1 day' AS created
                FROM vol_students st CROSS JOIN vol_labs vl
                WHERE (st.s + vl.l) % 10 < 7;
            INSERT INTO laboratory_reports (id, student_id, laboratory_work_id, status, current_version_number, points,
                                            allow_resubmit, create_date_utc)
                SELECT id, student_id, lab_id, status, 1, CASE WHEN status = 4 THEN 8 END, false, created FROM vol_reports;
            INSERT INTO laboratory_report_versions (id, laboratory_report_id, version_number, storage_path,
                    original_file_name, content_type, file_size_bytes, status, checked_date_utc, create_date_utc)
                SELECT gen_random_uuid(), r.id, v, 'laboratory-reports/x', 'r.pdf', 'application/pdf', 10,
                       CASE WHEN v = 1 AND r.status = 4 AND random() < 0.5 THEN 3 ELSE r.status END,
                       CASE WHEN r.status >= 3 THEN r.created + interval '1 day' END,
                       r.created - (2 - v) * interval '3 days'
                FROM vol_reports r CROSS JOIN generate_series(1, 2) v
                WHERE v = 2 OR r.status = 4;
            INSERT INTO laboratory_flag_attempts (id, student_id, laboratory_work_id, submitted_flag_hash,
                                                  submitted_flag_masked, is_correct, create_date_utc)
                SELECT gen_random_uuid(), st.id, vl.id, 'h', 'N***', a = 2 AND (st.s + vl.l) % 3 = 0,
                       timestamptz '2026-09-01' + ((st.s + vl.l + a) % 90) * interval '1 day'
                FROM vol_students st CROSS JOIN vol_labs vl CROSS JOIN generate_series(1, 2) a;
            INSERT INTO student_laboratory_hints (id, student_id, laboratory_work_id, laboratory_hint_id, open_date_utc)
                SELECT gen_random_uuid(), st.id, h.laboratory_work_id, h.id, now()
                FROM vol_students st
                JOIN laboratory_hints h ON h.laboratory_work_id IN (SELECT id FROM vol_labs)
                WHERE st.s % 3 = 0;
            """, new { Owner = owner }, default);
        // Как после autovacuum: статистика и карта видимости (нужна для index-only scan)
        await db.ExecuteAsync("VACUUM ANALYZE", null, default);

        return await db.QueryFirstOrDefaultAsync<Guid>(
            "SELECT id FROM groups WHERE name = 'VOL-7'", null, default);
    }

    async Task<Guid> CreateUser(UserRole role, string fullName)
    {
        var id = Guid.NewGuid();
        await db.ExecuteAsync("""
            INSERT INTO users (id, email, password, full_name, role, is_active, must_change_password, created_at, updated_at)
            VALUES (@Id, @Email, 'hash', @FullName, @Role, true, false, now(), now())
            """, new { Id = id, Email = $"user{++userCounter}@example.com", FullName = fullName, Role = (int)role }, default);
        return id;
    }

    async Task<Guid> CreateGroup(string name, Guid? owner)
    {
        var id = Guid.NewGuid();
        await db.ExecuteAsync("INSERT INTO groups (id, name, created_at) VALUES (@Id, @Name, now())",
            new { Id = id, Name = name }, default);
        if (owner.HasValue)
            await db.ExecuteAsync("INSERT INTO teacher_groups (teacher_id, group_id, added_at_utc) VALUES (@T, @G, now())",
                new { T = owner.Value, G = id }, default);
        return id;
    }

    async Task<Guid> AddStudent(Guid groupId, string fullName)
    {
        var id = await CreateUser(UserRole.Student, fullName);
        await db.ExecuteAsync("INSERT INTO user_groups (user_id, group_id) VALUES (@U, @G)",
            new { U = id, G = groupId }, default);
        return id;
    }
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

static async Task<bool> Throws(Func<Task> action)
{
    try
    {
        await action();
        return false;
    }
    catch (Infrastructure.Exceptions.Base.BaseException)
    {
        return true;
    }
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
