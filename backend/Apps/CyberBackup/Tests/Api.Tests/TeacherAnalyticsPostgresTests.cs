using System.Net;
using System.Text.Json;
using Api.Tests.Support;
using Application.DTO.Laboratories;
using Dapper;
using Domain.Laboratories.Enums;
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
using Xunit;

namespace Api.Tests;

/// <summary>
/// Аналитика группы на настоящем PostgreSQL через HTTP: контрольный набор данных, сверка с ведомостью
/// (все страницы), чужие группы, администратор, пустая группа, нулевое число плановых занятий, границы периода.
/// Запускается, только если задан CYBERBACKUP_TEST_POSTGRES.
/// </summary>
public sealed class TeacherAnalyticsPostgresTests : IAsyncLifetime
{
    private const string GroupName = "АН-КОНТРОЛЬ";
    private const int GroupSize = 25;

    private readonly Guid _teacher = Guid.NewGuid();
    private readonly Guid _otherTeacher = Guid.NewGuid();
    private readonly Guid _admin = Guid.NewGuid();
    private readonly Guid _group = Guid.NewGuid();
    private readonly Guid _foreignGroup = Guid.NewGuid();
    private readonly Guid _emptyGroup = Guid.NewGuid();
    private readonly Guid _noLessonsGroup = Guid.NewGuid();
    private readonly Guid _lab1 = Guid.NewGuid();
    private readonly Guid _lab2 = Guid.NewGuid();
    private readonly List<Guid> _students = [];
    private readonly string _schema = "analytics_" + Guid.NewGuid().ToString("N");
    private string _adminConnection = string.Empty;
    private IAsyncDbConnection _db = null!;
    private AnalyticsTestHost? _host;

    public async Task InitializeAsync()
    {
        _adminConnection = Environment.GetEnvironmentVariable(PostgresFactAttribute.ConnectionVariable) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(_adminConnection))
        {
            return;
        }

        await using (var admin = new NpgsqlConnection(_adminConnection))
        {
            await PostgresTestSchemas.CreateAsync(admin, _schema);
        }

        var connectionString = new NpgsqlConnectionStringBuilder(_adminConnection) { SearchPath = _schema }.ConnectionString;
        _db = new PostgresConnection(Options.Create(new PostgresOptions { ConnectionString = connectionString }));

        var services = new ServiceCollection();
        services.AddInfrastructure();
        services.AddSingleton(_db);
        using (var provider = services.BuildServiceProvider())
        {
            foreach (var migration in MigrationOrdering.Order(provider.GetServices<IDatabaseMigration>()))
            {
                await migration.MigrateUp(CancellationToken.None);
            }
        }

        await SeedAsync();
        _host = new AnalyticsTestHost(new GroupAnalyticsRepository(_db));
    }

    public async Task DisposeAsync()
    {
        _host?.Dispose();
        if (string.IsNullOrWhiteSpace(_adminConnection))
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(_adminConnection);
        await admin.ExecuteAsync($"DROP SCHEMA IF EXISTS {_schema} CASCADE");
    }

    [PostgresFact]
    public async Task Summary_matches_the_control_set_and_every_gradebook_page()
    {
        var body = await Analytics(_group, _teacher, "teacher", "?from=2026-11-02&to=2026-11-08");
        var summary = body.GetProperty("summary");

        Assert.Equal(GroupName, body.GetProperty("groupName").GetString());
        Assert.Equal(GroupSize, summary.GetProperty("studentCount").GetInt32());
        Assert.Equal(2, summary.GetProperty("laboratoryCount").GetInt32());
        Assert.Equal(30, summary.GetProperty("maxPossiblePoints").GetInt32());
        Assert.Equal(5.60m, summary.GetProperty("averagePoints").GetDecimal());
        Assert.Equal(26.0m, summary.GetProperty("completionPercent").GetDecimal());
        Assert.Equal(1, summary.GetProperty("examAllowedCount").GetInt32());
        Assert.Equal(8, summary.GetProperty("lessonsAttended").GetInt32());
        Assert.Equal(10, summary.GetProperty("totalLessons").GetInt32());
        Assert.Equal(80.0m, summary.GetProperty("attendancePercent").GetDecimal());
        Assert.Equal(1, summary.GetProperty("studentsWithAttendance").GetInt32());

        // Ведомость той же группы постранично (3 страницы по 10): средний балл, распределение и посещаемость совпадают
        var rows = await GradebookRows(_teacher, includeAll: false);
        Assert.Equal(GroupSize, rows.Count);
        Assert.Equal(Math.Round((decimal)rows.Average(x => x.TotalPoints), 2), summary.GetProperty("averagePoints").GetDecimal());
        Assert.Equal(13, rows.Sum(x => x.CompletedLaboratories));
        Assert.Equal(rows.Sum(x => x.LessonsAttended), summary.GetProperty("lessonsAttended").GetInt32());
        Assert.Equal(rows.Sum(x => x.TotalLessons), summary.GetProperty("totalLessons").GetInt32());
        Assert.Equal(ExpectedBuckets(rows.Select(x => x.TotalPoints), 30), Buckets(body));
        Assert.Equal(new List<(int, int, int)> { (0, 5, 15), (6, 11, 7), (12, 17, 0), (18, 23, 0), (24, 30, 3) }, Buckets(body));
    }

    [PostgresFact]
    public async Task Problem_laboratories_come_first_with_attempts_revisions_and_hints()
    {
        var body = await Analytics(_group, _teacher, "teacher", "");
        var labs = body.GetProperty("laboratories").EnumerateArray().ToList();

        Assert.Equal(2, labs.Count);
        var first = labs[0];
        Assert.Equal(_lab2, first.GetProperty("laboratoryId").GetGuid());
        Assert.Equal(12.0m, first.GetProperty("completionPercent").GetDecimal());
        Assert.Equal(3, first.GetProperty("acceptedCount").GetInt32());
        Assert.Equal(7, first.GetProperty("submittedCount").GetInt32());
        Assert.Equal(3, first.GetProperty("revisionRequiredCount").GetInt32());
        Assert.Equal(3, first.GetProperty("revisionRoundCount").GetInt32());
        Assert.Equal(20.00m, first.GetProperty("averagePoints").GetDecimal());
        Assert.Equal(JsonValueKind.Null, first.GetProperty("averageFlagAttempts").ValueKind);

        var second = labs[1];
        Assert.Equal(_lab1, second.GetProperty("laboratoryId").GetGuid());
        Assert.Equal(40.0m, second.GetProperty("completionPercent").GetDecimal());
        Assert.Equal(8.00m, second.GetProperty("averagePoints").GetDecimal());
        Assert.Equal(10, second.GetProperty("flagAttemptCount").GetInt32());
        Assert.Equal(3.33m, second.GetProperty("averageFlagAttempts").GetDecimal());
        Assert.Equal(2, second.GetProperty("flagSolvedCount").GetInt32());
        Assert.Equal(1, second.GetProperty("hintOpenCount").GetInt32());
        Assert.Equal(1, second.GetProperty("hintStudentCount").GetInt32());
    }

    [PostgresFact]
    public async Task Weekly_activity_respects_inclusive_period_bounds()
    {
        // Неделя 02.11–08.11: версия в 00:00 первого дня и в 23:59:59 последнего входят, проверка 09.11 — нет
        var single = Weeks(await Analytics(_group, _teacher, "teacher", "?from=2026-11-02&to=2026-11-08"));
        Assert.Equal(new List<(string, int, int, int, int)> { ("2026-11-02", 6, 1, 3, 1) }, single);

        // Сдвиг на день: версия 02.11 выпадает, проверка и флаг 09.11 попадают во вторую неделю
        var shifted = Weeks(await Analytics(_group, _teacher, "teacher", "?from=2026-11-03&to=2026-11-09"));
        Assert.Equal(new List<(string, int, int, int, int)> { ("2026-11-02", 5, 1, 3, 1), ("2026-11-09", 0, 1, 0, 1) }, shifted);

        // Один день: одна неделя
        var oneDay = Weeks(await Analytics(_group, _teacher, "teacher", "?from=2026-11-04&to=2026-11-04"));
        Assert.Equal(new List<(string, int, int, int, int)> { ("2026-11-02", 3, 0, 0, 0) }, oneDay);

        // Наибольший период — 53 недели, точек не больше 54
        var longest = Weeks(await Analytics(_group, _teacher, "teacher", "?from=2025-11-25&to=2026-11-30"));
        Assert.InRange(longest.Count, 53, 54);
        // Все 17 версий контрольной группы (10 по работе 1 и 7 по работе 2)
        Assert.Equal(17, longest.Sum(x => x.Submitted));
    }

    [PostgresFact]
    public async Task Teacher_cannot_open_foreign_or_missing_group()
    {
        using var foreign = await _host!.Get(Url(_foreignGroup, ""), _teacher, "teacher");
        using var notMine = await _host.Get(Url(_group, ""), _otherTeacher, "teacher");
        using var missing = await _host.Get(Url(Guid.NewGuid(), ""), _teacher, "teacher");

        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, notMine.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("group.not_found", (await AnalyticsTestHost.Json(notMine)).GetProperty("code").GetString());
    }

    [PostgresFact]
    public async Task Admin_sees_any_group_with_all_laboratories_like_the_admin_gradebook()
    {
        var body = await Analytics(_group, _admin, "admin", "");
        var summary = body.GetProperty("summary");

        // Админ видит и работу второго преподавателя без ограничения групп; работа чужой группы и черновик не входят
        Assert.Equal(3, summary.GetProperty("laboratoryCount").GetInt32());
        Assert.Equal(35, summary.GetProperty("maxPossiblePoints").GetInt32());
        var rows = await GradebookRows(_admin, includeAll: true);
        Assert.All(rows, x => Assert.Equal(3, x.TotalLaboratories));
        Assert.Equal(Math.Round((decimal)rows.Average(x => x.TotalPoints), 2), summary.GetProperty("averagePoints").GetDecimal());

        using var foreign = await _host!.Get(Url(_foreignGroup, ""), _admin, "superadmin");
        Assert.Equal(HttpStatusCode.OK, foreign.StatusCode);
    }

    [PostgresFact]
    public async Task Empty_group_has_no_averages_and_zero_buckets()
    {
        var body = await Analytics(_emptyGroup, _teacher, "teacher", "?from=2026-11-02&to=2026-11-15");
        var summary = body.GetProperty("summary");

        Assert.Equal(0, summary.GetProperty("studentCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, summary.GetProperty("averagePoints").ValueKind);
        Assert.Equal(JsonValueKind.Null, summary.GetProperty("completionPercent").ValueKind);
        Assert.Equal(JsonValueKind.Null, summary.GetProperty("attendancePercent").ValueKind);
        Assert.All(Buckets(body), x => Assert.Equal(0, x.Count));
        Assert.Equal(2, Weeks(body).Count);
        Assert.All(body.GetProperty("laboratories").EnumerateArray(),
            x => Assert.Equal(JsonValueKind.Null, x.GetProperty("completionPercent").ValueKind));
    }

    [PostgresFact]
    public async Task Zero_planned_lessons_give_no_attendance_data()
    {
        var summary = (await Analytics(_noLessonsGroup, _teacher, "teacher", "")).GetProperty("summary");

        Assert.Equal(1, summary.GetProperty("studentCount").GetInt32());
        Assert.Equal(0, summary.GetProperty("totalLessons").GetInt32());
        Assert.Equal(0, summary.GetProperty("studentsWithAttendance").GetInt32());
        Assert.Equal(JsonValueKind.Null, summary.GetProperty("attendancePercent").ValueKind);
    }

    private static string Url(Guid group, string query) => $"/public/api/v1/teacher/analytics/groups/{group}{query}";

    private async Task<JsonElement> Analytics(Guid group, Guid user, string role, string query)
    {
        using var response = await _host!.Get(Url(group, query), user, role);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return await AnalyticsTestHost.Json(response);
    }

    private async Task<List<TeacherGradebookItemDto>> GradebookRows(Guid user, bool includeAll)
    {
        var repository = new LaboratoryRepository(_db);
        var rows = new List<TeacherGradebookItemDto>();
        for (var page = 1; ; page++)
        {
            var result = await repository.GetTeacherGradebookAsync(
                new GetTeacherGradebookRequest { GroupName = GroupName, Page = page, PageSize = 10 },
                user, includeAll, CancellationToken.None);
            rows.AddRange(result.Items);
            if (rows.Count >= result.TotalCount || result.Items.Count == 0)
            {
                Assert.True(page >= 3, "control group spans several gradebook pages");
                return rows;
            }
        }
    }

    private static List<(int From, int To, int Count)> ExpectedBuckets(IEnumerable<int> totals, int max)
    {
        var n = Math.Min(5, max);
        var counts = new int[n];
        foreach (var total in totals)
        {
            counts[Math.Clamp(total * n / max, 0, n - 1)]++;
        }

        return Enumerable.Range(0, n)
            .Select(i => ((int)Math.Ceiling(i * max / (double)n),
                i == n - 1 ? max : (int)Math.Ceiling((i + 1) * max / (double)n) - 1, counts[i]))
            .ToList();
    }

    private static List<(int From, int To, int Count)> Buckets(JsonElement body) => body.GetProperty("distribution")
        .EnumerateArray()
        .Select(x => (x.GetProperty("from").GetInt32(), x.GetProperty("to").GetInt32(), x.GetProperty("studentCount").GetInt32()))
        .ToList();

    private static List<(string Week, int Submitted, int Accepted, int Revision, int Flags)> Weeks(JsonElement body) => body
        .GetProperty("weekly")
        .EnumerateArray()
        .Select(x => (x.GetProperty("weekStart").GetString()!, x.GetProperty("submitted").GetInt32(),
            x.GetProperty("accepted").GetInt32(), x.GetProperty("revisionRequested").GetInt32(),
            x.GetProperty("flagsSolved").GetInt32()))
        .ToList();

    private async Task SeedAsync()
    {
        await Execute("""
            INSERT INTO users (id, email, password, full_name, role, is_active, must_change_password, created_at, updated_at)
            VALUES (@Teacher, 't@example.com', 'x', 'Преподаватель', 1, true, false, now(), now()),
                   (@Other, 'o@example.com', 'x', 'Другой преподаватель', 1, true, false, now(), now()),
                   (@Admin, 'a@example.com', 'x', 'Администратор', 2, true, false, now(), now());
            INSERT INTO groups (id, name, created_at)
            VALUES (@Group, @GroupName, now()), (@Foreign, 'АН-ЧУЖАЯ', now()),
                   (@Empty, 'АН-ПУСТАЯ', now()), (@NoLessons, 'АН-БЕЗ-ЗАНЯТИЙ', now());
            INSERT INTO teacher_groups (teacher_id, group_id, added_at_utc)
            VALUES (@Teacher, @Group, now()), (@Teacher, @Empty, now()), (@Teacher, @NoLessons, now()),
                   (@Other, @Foreign, now());
            """, new
        {
            Teacher = _teacher, Other = _otherTeacher, Admin = _admin, Group = _group, GroupName,
            Foreign = _foreignGroup, Empty = _emptyGroup, NoLessons = _noLessonsGroup
        });

        for (var i = 0; i < GroupSize; i++)
        {
            _students.Add(await Student(_group, $"Студент {i:D2}"));
        }

        var noLessonsStudent = await Student(_noLessonsGroup, "Студент без занятий");
        var foreignStudent = await Student(_foreignGroup, "Студент чужой группы");

        // Работы: две — преподавателя для группы, одна — его же для чужой группы, одна — другого преподавателя
        // без ограничения групп (видна только админу), один черновик
        var foreignLab = Guid.NewGuid();
        var otherLab = Guid.NewGuid();
        await Lab(_lab1, "Работа 1", 10, _teacher, hasFlag: true, published: true);
        await Lab(_lab2, "Работа 2", 20, _teacher, hasFlag: false, published: true, restrictTo: _group);
        await Lab(foreignLab, "Работа чужой группы", 30, _teacher, hasFlag: false, published: true, restrictTo: _foreignGroup);
        await Lab(otherLab, "Работа другого", 5, _otherTeacher, hasFlag: false, published: true);
        await Lab(Guid.NewGuid(), "Черновик", 50, _teacher, hasFlag: false, published: false);

        // Работа 1: 10 принятых отчётов (5 × 10 баллов, 5 × 6), s0 — в первый миг недели 02.11, s1 — в последний
        var accepted = LaboratoryReportStatus.Accepted;
        await Report(_students[0], _lab1, accepted, 10, [(At(2026, 11, 2), At(2026, 11, 3), accepted)]);
        await Report(_students[1], _lab1, accepted, 10,
            [(At(2026, 11, 8).AddDays(1).AddSeconds(-1), At(2026, 11, 9), accepted)]);
        for (var i = 2; i < 10; i++)
        {
            await Report(_students[i], _lab1, accepted, i < 5 ? 10 : 6, [(At(2026, 10, 20), At(2026, 10, 21), accepted)]);
        }

        // Работа 2: 3 принятых, 3 на доработке (по одному возврату), 1 ждёт проверки
        for (var i = 0; i < 3; i++)
        {
            await Report(_students[i], _lab2, accepted, 20, [(At(2026, 10, 21), At(2026, 10, 22), accepted)]);
        }

        var revision = LaboratoryReportStatus.RevisionRequired;
        for (var i = 3; i < 6; i++)
        {
            await Report(_students[i], _lab2, revision, null, [(At(2026, 11, 4), At(2026, 11, 5), revision)]);
        }

        await Report(_students[6], _lab2, LaboratoryReportStatus.Submitted, null,
            [(At(2026, 11, 6), null, LaboratoryReportStatus.Submitted)]);

        // Отчёт чужой группы по работе преподавателя в группу не входит
        await Report(foreignStudent, foreignLab, accepted, 30, [(At(2026, 11, 4), At(2026, 11, 5), accepted)]);

        // Флаги работы 1: s0 — 2 неверных, верный 05.11 и ещё верный позже; s1 — верный 09.11; s10 — 5 неверных
        await Flag(_students[0], _lab1, false, At(2026, 11, 4));
        await Flag(_students[0], _lab1, false, At(2026, 11, 4).AddHours(1));
        await Flag(_students[0], _lab1, true, At(2026, 11, 5));
        await Flag(_students[0], _lab1, true, At(2026, 11, 20));
        await Flag(_students[1], _lab1, true, At(2026, 11, 9).AddHours(12));
        for (var i = 0; i < 5; i++)
        {
            await Flag(_students[10], _lab1, false, At(2026, 11, 6).AddMinutes(i));
        }

        var hint = Guid.NewGuid();
        await Execute("""
            INSERT INTO laboratory_hints (id, laboratory_work_id, order_number, text, penalty_points, create_date_utc)
            VALUES (@Hint, @Lab, 1, 'Подсказка', 1, now());
            INSERT INTO student_laboratory_hints (id, student_id, laboratory_work_id, laboratory_hint_id, open_date_utc)
            VALUES (gen_random_uuid(), @Student, @Lab, @Hint, now());
            """, new { Hint = hint, Lab = _lab1, Student = _students[10] });

        // Посещаемость: s0 — 8 из 10 и допуск, s1 — запись с нулём плановых; в группе без занятий — только ноль
        await Attendance(_students[0], _group, 8, 10, examAllowed: true);
        await Attendance(_students[1], _group, 0, 0, examAllowed: false);
        await Attendance(noLessonsStudent, _noLessonsGroup, 0, 0, examAllowed: false);
    }

    private static DateTimeOffset At(int year, int month, int day) => new(year, month, day, 0, 0, 0, TimeSpan.Zero);

    private Task Execute(string sql, object param) => _db.ExecuteAsync(sql, param, CancellationToken.None);

    private async Task<Guid> Student(Guid group, string fullName)
    {
        var id = Guid.NewGuid();
        await Execute("""
            INSERT INTO users (id, email, password, full_name, role, is_active, must_change_password, created_at, updated_at)
            VALUES (@Id, @Email, 'x', @FullName, 0, true, false, now(), now());
            INSERT INTO user_groups (user_id, group_id) VALUES (@Id, @Group);
            """, new { Id = id, Email = $"{id:N}@example.com", FullName = fullName, Group = group });
        return id;
    }

    private Task Lab(Guid id, string title, int maxPoints, Guid owner, bool hasFlag, bool published, Guid? restrictTo = null)
        => Execute("""
            INSERT INTO laboratory_works (id, title, short_description, description, narrative, goal, difficulty, block,
                                          max_points, has_flag, is_published, sort_order, create_date_utc,
                                          created_by_teacher_id, restrict_to_groups)
            VALUES (@Id, @Title, '', '', '', '', 1, 'Блок', @MaxPoints, @HasFlag, @Published, 1, now(), @Owner,
                    @RestrictTo IS NOT NULL);
            INSERT INTO laboratory_groups (laboratory_work_id, group_id)
            SELECT @Id, @RestrictTo WHERE @RestrictTo IS NOT NULL;
            """, new { Id = id, Title = title, MaxPoints = maxPoints, HasFlag = hasFlag, Published = published, Owner = owner, RestrictTo = restrictTo });

    private async Task Report(Guid student, Guid lab, LaboratoryReportStatus status, int? points,
        (DateTimeOffset Created, DateTimeOffset? Checked, LaboratoryReportStatus Status)[] versions)
    {
        var reportId = Guid.NewGuid();
        await Execute("""
            INSERT INTO laboratory_reports (id, student_id, laboratory_work_id, status, current_version_number, points,
                                            allow_resubmit, create_date_utc)
            VALUES (@Id, @Student, @Lab, @Status, @Versions, @Points, false, @Created);
            """, new { Id = reportId, Student = student, Lab = lab, Status = (int)status, Versions = versions.Length, Points = points, versions[0].Created });

        for (var i = 0; i < versions.Length; i++)
        {
            await Execute("""
                INSERT INTO laboratory_report_versions (id, laboratory_report_id, version_number, storage_path,
                    original_file_name, content_type, file_size_bytes, status, checked_date_utc, create_date_utc)
                VALUES (gen_random_uuid(), @Report, @Number, 'laboratory-reports/x', 'report.pdf', 'application/pdf', 10,
                        @Status, @Checked, @Created);
                """, new { Report = reportId, Number = i + 1, Status = (int)versions[i].Status, versions[i].Checked, versions[i].Created });
        }
    }

    private Task Flag(Guid student, Guid lab, bool isCorrect, DateTimeOffset at) => Execute("""
        INSERT INTO laboratory_flag_attempts (id, student_id, laboratory_work_id, submitted_flag_hash, submitted_flag_masked,
                                              is_correct, create_date_utc)
        VALUES (gen_random_uuid(), @Student, @Lab, 'hash', 'N***', @IsCorrect, @At);
        """, new { Student = student, Lab = lab, IsCorrect = isCorrect, At = at });

    private Task Attendance(Guid student, Guid group, int attended, int total, bool examAllowed) => Execute("""
        INSERT INTO student_gradebook_records (id, student_id, group_id, attendance_percent, lessons_attended, total_lessons,
                                               is_exam_allowed, has_automatic_grade, update_date_utc)
        VALUES (gen_random_uuid(), @Student, @Group,
                CASE WHEN @Total > 0 THEN ROUND(@Attended::numeric / @Total * 100, 2) ELSE 0 END,
                @Attended, @Total, @ExamAllowed, false, now());
        """, new { Student = student, Group = group, Attended = attended, Total = total, ExamAllowed = examAllowed });
}
