using System.Reflection;
using Application.DTO.Laboratories;
using Dapper;
using Domain.Laboratories.Enums;
using Infrastructure.Repositories;
using Npgsql;

/// <summary>
/// CB-13: оптимизация запросов лабораторных по результатам нагрузки (CB-12) на данных LaboratoryQueryChecks
/// (~6000 студентов в 300 группах, 120 преподавателей, 400 работ, ~60000 отчётов) плюс подсказки и попытки флага.
/// Для каждого запроса: сверка нового запроса со старым (LegacyLaboratoryQueries) на множестве студентов,
/// преподавателей и фильтров, замер «было/стало» и проверка плана
/// </summary>
static class OptimizationChecks
{
    private const int Repeats = 30;

    public static async Task RunAsync(PlanCapturingConnection db, string connectionString)
    {
        await SeedFlagsAndHintsAsync(db);
        var repository = new LaboratoryRepository(db);

        Console.WriteLine("CB-13 optimizations on volume:");
        await StudentLaboratoriesAsync(db, repository);
        await LeaderboardAsync(db, repository);
        await GradebookAsync(db, repository);
        await AutoPrepareAsync(connectionString);
        await PoolBudgetAsync(connectionString);
    }

    /// <summary>Подсказки со штрафом, открытые подсказки и верные/неверные попытки флага — для рейтинга и списка</summary>
    private static Task SeedFlagsAndHintsAsync(PlanCapturingConnection db) => db.ExecuteAsync("""
        INSERT INTO laboratory_hints (id, laboratory_work_id, order_number, title, text, penalty_points, create_date_utc)
        SELECT gen_random_uuid(), lw.id, n, 'Подсказка', 'Текст', n * 2, now()
        FROM laboratory_works lw CROSS JOIN generate_series(1, 2) n
        WHERE lw.title LIKE 'Работа %';
        WITH st AS (SELECT id, row_number() OVER (ORDER BY email) AS n FROM users WHERE role = 0 AND email LIKE 'page%'),
             lw AS (SELECT id, row_number() OVER (ORDER BY sort_order) AS n FROM laboratory_works WHERE title LIKE 'Работа %')
        INSERT INTO laboratory_flag_attempts (id, student_id, laboratory_work_id, submitted_flag_hash, submitted_flag_masked,
                                              is_correct, create_date_utc)
        SELECT gen_random_uuid(), st.id, lw.id, 'h', 'NEO{***}', (st.n + lw.n) % 3 <> 0, now() - (st.n % 100) * interval '1 hour'
        FROM st JOIN lw ON (st.n + lw.n) % 25 = 0;
        INSERT INTO student_laboratory_hints (id, student_id, laboratory_work_id, laboratory_hint_id, open_date_utc)
        SELECT gen_random_uuid(), fa.student_id, fa.laboratory_work_id, h.id, now()
        FROM (SELECT DISTINCT student_id, laboratory_work_id FROM laboratory_flag_attempts) fa
        JOIN laboratory_hints h ON h.laboratory_work_id = fa.laboratory_work_id
        WHERE h.order_number = 1 OR hashtext(fa.student_id::text) % 4 = 0;
        INSERT INTO student_gradebook_records (id, student_id, attendance_percent, is_exam_allowed, has_automatic_grade,
                                               update_date_utc, lessons_attended, total_lessons)
        SELECT gen_random_uuid(), id, 75, n % 2 = 0, n % 5 = 0, now(), 12, 16
        FROM (SELECT id, row_number() OVER (ORDER BY email) AS n FROM users WHERE role = 0 AND email LIKE 'page%') st
        WHERE n % 3 = 0;
        ANALYZE laboratory_hints; ANALYZE laboratory_flag_attempts; ANALYZE student_laboratory_hints;
        ANALYZE student_gradebook_records;
        """, null, default);

    private static async Task StudentLaboratoriesAsync(PlanCapturingConnection db, LaboratoryRepository repository)
    {
        var students = (await db.QueryAsync<Guid>("""
            SELECT id FROM users WHERE role = 0 AND email LIKE 'page%' ORDER BY email LIMIT 40
            """, null, default)).ToList();
        // Студент без группы и студент с наибольшим числом отчётов
        students.Add(await db.QueryFirstOrDefaultAsync<Guid>("""
            SELECT u.id FROM users u WHERE u.role = 0 AND NOT EXISTS (SELECT 1 FROM user_groups ug WHERE ug.user_id = u.id) LIMIT 1
            """, null, default));
        students.Add(await db.QueryFirstOrDefaultAsync<Guid>("""
            SELECT student_id FROM laboratory_reports GROUP BY student_id ORDER BY count(*) DESC LIMIT 1
            """, null, default));

        var requests = new List<GetLaboratoryListRequest>
        {
            new() { Page = 1, PageSize = 20 },
            new() { Page = 2, PageSize = 20 },
            new() { Page = 3, PageSize = 7 },
            new() { Page = 1000, PageSize = 20 },
            new() { Page = 1, PageSize = 100, Search = "работа 1" },
            new() { Page = 1, PageSize = 20, Block = "Блок 3" },
            new() { Page = 1, PageSize = 20, Difficulty = LaboratoryDifficulty.Medium },
        };
        requests.AddRange(Enum.GetValues<StudentLaboratoryStatus>()
            .SelectMany(x => new GetLaboratoryListRequest[] { new() { Status = x }, new() { Status = x, Page = 2, PageSize = 3 },
                new() { Status = x, Page = 500 } }));

        var compared = 0;
        foreach (var student in students)
        {
            foreach (var request in requests)
            {
                var actual = await repository.GetStudentLaboratoriesAsync(student, request, default);
                await using var connection = await db.CreateConnectionAsync(default);
                var expected = await LegacyLaboratoryQueries.StudentLaboratoriesAsync(connection, student, request);
                Perf.Check(actual.TotalCount == expected.TotalCount,
                    $"student list total equals the old query ({student}, {request}): {actual.TotalCount} vs {expected.TotalCount}");
                Perf.Check(actual.Items.Select(x => x with { DifficultyName = "", StatusName = "" }).SequenceEqual(expected.Items),
                    $"student list items equal the old query ({student}, {request})");
                compared++;
            }
        }

        var sample = students[^1];
        var first = new GetLaboratoryListRequest { Page = 1, PageSize = 20 };
        var newPlans = await db.PlansOf(() => repository.GetStudentLaboratoriesAsync(sample, first, default));
        var oldPlans = await db.PlansOf(async () =>
        {
            await using var connection = await db.CreateConnectionAsync(default);
            await LegacyLaboratoryQueries.StudentLaboratoriesAsync(connection, sample, first);
        });
        Perf.Check(newPlans.Count == 1 && oldPlans.Count == 2, "student list is one statement instead of COUNT + page");

        var (before, after) = await CompareAsync(db,
            connection => LegacyLaboratoryQueries.StudentLaboratoriesAsync(connection, sample, first),
            () => repository.GetStudentLaboratoriesAsync(sample, first, default));
        Console.WriteLine($"  student list: {compared} requests equal the old query; statements {oldPlans.Count} -> {newPlans.Count}; " +
                          $"x{Repeats}: {Perf.Ms(before)} -> {Perf.Ms(after)}");
    }

    private static async Task LeaderboardAsync(PlanCapturingConnection db, LaboratoryRepository repository)
    {
        // По студенту из 60 разных групп, студент без группы и студент из группы без работ
        var students = (await db.QueryAsync<Guid>("""
            SELECT DISTINCT ON (ug.group_id) ug.user_id
            FROM user_groups ug JOIN users u ON u.id = ug.user_id AND u.role = 0
            ORDER BY ug.group_id, ug.user_id
            LIMIT 60
            """, null, default)).ToList();
        students.Add(await db.QueryFirstOrDefaultAsync<Guid>("""
            SELECT u.id FROM users u WHERE u.role = 0 AND NOT EXISTS (SELECT 1 FROM user_groups ug WHERE ug.user_id = u.id) LIMIT 1
            """, null, default));

        var nonZero = 0;
        foreach (var student in students)
        {
            var actual = await repository.GetGroupLeaderboardAsync(student, default);
            await using var connection = await db.CreateConnectionAsync(default);
            var expected = await LegacyLaboratoryQueries.LeaderboardAsync(connection, student);
            Perf.Check(Ordered(actual.Items).SequenceEqual(Ordered(expected)), $"leaderboard equals the old query for {student}");
            Perf.Check(actual.CurrentUserRank == (expected.FirstOrDefault(x => x.IsCurrentUser)?.Rank ?? 0), "current rank is kept");
            nonZero += actual.Items.Count(x => x.EarnedPoints > 0);
        }

        // Только чтобы сравнение не прошло на пустых данных. С правилом L-22 студенту видны лишь работы преподавателей
        // его группы, поэтому строк с баллами в случайных данных 30–120, а не сотни
        Perf.Check(nonZero > 10, $"leaderboard data has earned points from reports and flags ({nonZero})");
        var sample = students[0];
        var newPlans = await db.PlansOf(() => repository.GetGroupLeaderboardAsync(sample, default));
        var oldPlans = await db.PlansOf(async () =>
        {
            await using var connection = await db.CreateConnectionAsync(default);
            await LegacyLaboratoryQueries.LeaderboardAsync(connection, sample);
        });
        Perf.Check(!SeqScans(newPlans).Any(x => x.Contains("laboratory_reports", StringComparison.Ordinal)
                                               || x.Contains("laboratory_flag_attempts", StringComparison.Ordinal)),
            "the new leaderboard reads reports and flags of the group only. Plan:\n" + string.Join("\n", newPlans));

        var (before, after) = await CompareAsync(db,
            connection => LegacyLaboratoryQueries.LeaderboardAsync(connection, sample),
            () => repository.GetGroupLeaderboardAsync(sample, default));
        Perf.Check(after < before, "group-first leaderboard is faster than the whole-table aggregate");
        Console.WriteLine($"  leaderboard: {students.Count} students equal the old query; seq scans " +
                          $"[{string.Join("; ", SeqScans(oldPlans))}] -> [{string.Join("; ", SeqScans(newPlans))}]; " +
                          $"x{Repeats}: {Perf.Ms(before)} -> {Perf.Ms(after)}");
    }

    private static async Task GradebookAsync(PlanCapturingConnection db, LaboratoryRepository repository)
    {
        // Сначала преподаватели с группами (первый — для плана и замера), затем без групп (пустая ведомость)
        var teachers = (await db.QueryAsync<Guid>("""
            SELECT t.id FROM perf_teachers t
            ORDER BY NOT EXISTS (SELECT 1 FROM teacher_groups tg WHERE tg.teacher_id = t.id), t.n
            LIMIT 12
            """, null, default)).ToList();
        teachers.AddRange(await db.QueryAsync<Guid>("""
            SELECT t.id FROM perf_teachers t
            WHERE NOT EXISTS (SELECT 1 FROM teacher_groups tg WHERE tg.teacher_id = t.id)
            ORDER BY t.n LIMIT 3
            """, null, default));
        var groupName = await db.QueryFirstOrDefaultAsync<string>("""
            SELECT g.name FROM teacher_groups tg JOIN groups g ON g.id = tg.group_id WHERE tg.teacher_id = @Teacher LIMIT 1
            """, new { Teacher = teachers[0] }, default);
        var requests = new List<GetTeacherGradebookRequest>
        {
            new() { Page = 1, PageSize = 20 },
            new() { Page = 3, PageSize = 20 },
            new() { Page = 1, PageSize = 100 },
            new() { Page = 400, PageSize = 20 },
            new() { GroupName = groupName },
            new() { IsExamAllowed = true },
            new() { IsExamAllowed = false, Page = 2, PageSize = 5 },
            new() { Search = "пагинов а" },
        };

        var query = typeof(LaboratoryRepository).GetMethod("QueryTeacherGradebookAsync", BindingFlags.NonPublic | BindingFlags.Instance)
                    ?? throw new InvalidOperationException("Failed: QueryTeacherGradebookAsync not found");
        var compared = 0;
        var singles = 0;
        var matrices = 0;
        foreach (var (teacher, includeAll) in teachers.Select(x => (x, false)).Append((teachers[0], true)))
        {
            foreach (var request in requests)
            {
                var actual = await repository.GetTeacherGradebookAsync(request, teacher, includeAll, default);
                await using var connection = await db.CreateConnectionAsync(default);
                var expected = await LegacyLaboratoryQueries.TeacherGradebookAsync(connection, request, null, teacher, includeAll);
                Perf.Check(actual.TotalCount == expected.TotalCount && actual.Items.SequenceEqual(expected.Items),
                    $"gradebook equals the old query (teacher {teacher}, all {includeAll}, {request}): " +
                    $"{actual.TotalCount}/{actual.Items.Count} vs {expected.TotalCount}/{expected.Items.Count}");
                compared++;
            }

            // Матрица ведомости (редизайн) берёт тех же студентов от групп преподавателя: строки страницы и итоги
            // совпадают со старой ведомостью с теми же группой, поиском и страницей
            foreach (var matrixRequest in new[]
                     {
                         new GetTeacherGradebookMatrixRequest { Page = 1, PageSize = 50 },
                         new GetTeacherGradebookMatrixRequest { GroupName = groupName, Page = 1, PageSize = 20 },
                         new GetTeacherGradebookMatrixRequest { Search = "пагинов", Page = 2, PageSize = 7 },
                     })
            {
                var matrix = await repository.GetTeacherGradebookMatrixAsync(matrixRequest, teacher, includeAll, default);
                await using var connection = await db.CreateConnectionAsync(default);
                var expected = await LegacyLaboratoryQueries.TeacherGradebookAsync(connection, new GetTeacherGradebookRequest
                {
                    GroupName = matrixRequest.GroupName, Search = matrixRequest.Search,
                    Page = matrixRequest.Page, PageSize = matrixRequest.PageSize
                }, null, teacher, includeAll);
                Perf.Check(matrix.TotalCount == expected.TotalCount
                           && matrix.Items.Select(x => (x.StudentId, x.FullName, x.GroupName, x.IsExamAllowed, x.TotalPoints))
                               .SequenceEqual(expected.Items.Select(x => (x.StudentId, x.FullName, x.GroupName, x.IsExamAllowed, x.TotalPoints))),
                    $"gradebook matrix rows equal the old gradebook (teacher {teacher}, all {includeAll}, {matrixRequest})");
                matrices++;
            }

            // Строка одного студента после правки ведомости — тот же запрос с @StudentId
            var first = (await repository.GetTeacherGradebookAsync(new GetTeacherGradebookRequest(), teacher, includeAll, default))
                .Items.FirstOrDefault();
            if (first is null)
            {
                continue;
            }

            var student = first.StudentId;
            singles++;
            var one = await (Task<PagedResultDto<TeacherGradebookItemDto>>)query.Invoke(repository,
                [new GetTeacherGradebookRequest { Page = 1, PageSize = 1 }, student, teacher, includeAll, CancellationToken.None])!;
            await using (var connection = await db.CreateConnectionAsync(default))
            {
                var expectedOne = await LegacyLaboratoryQueries.TeacherGradebookAsync(connection,
                    new GetTeacherGradebookRequest { Page = 1, PageSize = 1 }, student, teacher, includeAll);
                Perf.Check(one.TotalCount == expectedOne.TotalCount && one.Items.SequenceEqual(expectedOne.Items),
                    "single student gradebook row equals the old query");
            }
        }

        Perf.Check(singles >= 5, $"single gradebook rows compared for teachers with students: {singles}");
        var page = new GetTeacherGradebookRequest { Page = 1, PageSize = 20 };
        var teacherId = teachers[0];
        var newPlans = await db.PlansOf(() => repository.GetTeacherGradebookAsync(page, teacherId, false, default));
        var oldPlans = await db.PlansOf(async () =>
        {
            await using var connection = await db.CreateConnectionAsync(default);
            await LegacyLaboratoryQueries.TeacherGradebookAsync(connection, page, null, teacherId, false);
        });
        Perf.Check(newPlans.Count == 1 && !SeqScans(newPlans).Any(x => x.Contains("Seq Scan on users", StringComparison.Ordinal)
                                                                       || x.Contains("Seq Scan on user_groups", StringComparison.Ordinal)),
            "the new teacher gradebook is one statement that starts from the teacher's groups. Plan:\n" + string.Join("\n", newPlans));

        var (before, after) = await CompareAsync(db,
            connection => LegacyLaboratoryQueries.TeacherGradebookAsync(connection, page, null, teacherId, false),
            () => repository.GetTeacherGradebookAsync(page, teacherId, false, default));
        var (adminBefore, adminAfter) = await CompareAsync(db,
            connection => LegacyLaboratoryQueries.TeacherGradebookAsync(connection, page, null, teacherId, true),
            () => repository.GetTeacherGradebookAsync(page, teacherId, true, default));
        Perf.Check(after < before, "teacher gradebook from the teacher's groups is faster than the scan of all users");
        Console.WriteLine($"  gradebook: {compared} requests + {singles} single rows + {matrices} matrix pages equal the old query; statements {oldPlans.Count} -> {newPlans.Count}; " +
                          $"seq scans [{string.Join("; ", SeqScans(oldPlans).Distinct())}] -> [{string.Join("; ", SeqScans(newPlans).Distinct())}]; " +
                          $"teacher x{Repeats}: {Perf.Ms(before)} -> {Perf.Ms(after)}, admin x{Repeats}: {Perf.Ms(adminBefore)} -> {Perf.Ms(adminAfter)}");
    }

    /// <summary>
    /// Автоподготовка Npgsql (Max Auto Prepare): повторяющийся запрос списка работ планируется один раз на соединение
    /// </summary>
    private static async Task AutoPrepareAsync(string connectionString)
    {
        var prepared = new NpgsqlConnectionStringBuilder(connectionString) { MaxAutoPrepare = 20, AutoPrepareMinUsages = 2 };
        var plain = new LaboratoryRepository(new PlanCapturingConnection(connectionString));
        var auto = new LaboratoryRepository(new PlanCapturingConnection(prepared.ConnectionString));
        var students = new List<Guid>();
        await using (var connection = new NpgsqlConnection(connectionString))
        {
            students.AddRange(await connection.QueryAsync<Guid>(
                "SELECT student_id FROM laboratory_reports GROUP BY student_id ORDER BY count(*) DESC LIMIT 20"));
        }

        var request = new GetLaboratoryListRequest { Page = 1, PageSize = 20 };
        async Task<TimeSpan> Run(LaboratoryRepository repository)
        {
            foreach (var student in students) await repository.GetStudentLaboratoriesAsync(student, request, default);
            return await Perf.Measure(async () =>
            {
                for (var i = 0; i < 10; i++)
                    foreach (var student in students) await repository.GetStudentLaboratoriesAsync(student, request, default);
            });
        }

        var withoutPrepare = await Run(plain);
        var withPrepare = await Run(auto);
        var withoutAgain = await Run(plain);
        var withAgain = await Run(auto);
        var calls = students.Count * 10;

        // После десятков выполнений PostgreSQL может перейти на generic план подготовленного оператора —
        // результаты обязаны совпасть с неподготовленным запросом при любых фильтрах
        var variants = new List<GetLaboratoryListRequest> { request, new() { Page = 2, PageSize = 5 }, new() { Search = "работа 1" } };
        variants.AddRange(Enum.GetValues<StudentLaboratoryStatus>().Select(x => new GetLaboratoryListRequest { Status = x }));
        var preparedCompared = 0;
        for (var round = 0; round < 3; round++)
        {
            foreach (var student in students)
            {
                foreach (var variant in variants)
                {
                    var expected = await plain.GetStudentLaboratoriesAsync(student, variant, default);
                    var actual = await auto.GetStudentLaboratoriesAsync(student, variant, default);
                    Perf.Check(actual.TotalCount == expected.TotalCount && actual.Items.SequenceEqual(expected.Items),
                        $"prepared student list equals the unprepared one ({student}, {variant})");
                    preparedCompared++;
                }

                var leaderboard = await auto.GetGroupLeaderboardAsync(student, default);
                Perf.Check(Ordered(leaderboard.Items).SequenceEqual(Ordered((await plain.GetGroupLeaderboardAsync(student, default)).Items)),
                    $"prepared leaderboard equals the unprepared one ({student})");
            }
        }

        Console.WriteLine($"  prepared statements: {preparedCompared} student lists and {students.Count * 3} leaderboards equal unprepared");
        Console.WriteLine($"  student list x{calls}, Max Auto Prepare=0 -> 20: {Perf.Ms(withoutPrepare)} / {Perf.Ms(withoutAgain)} -> " +
                          $"{Perf.Ms(withPrepare)} / {Perf.Ms(withAgain)}");
    }

    /// <summary>
    /// Бюджет соединений: два экземпляра API под всплеском запросов. Прежний пул (Maximum Pool Size=100 при
    /// max_connections=100) упирается в лимит сервера и получает 53300 too many clients; пул 40 на экземпляр
    /// укладывается в лимит с резервом — лишние запросы ждут свободное соединение, а не падают
    /// </summary>
    private static async Task PoolBudgetAsync(string connectionString)
    {
        int maxConnections;
        await using (var connection = new NpgsqlConnection(connectionString))
        {
            maxConnections = int.Parse(await connection.ExecuteScalarAsync<string>("SHOW max_connections") ?? "100");
        }

        const int instances = 2;
        const int burstPerInstance = 120;
        async Task<(int Errors, int Peak, TimeSpan Elapsed)> Burst(int poolSize)
        {
            var pools = Enumerable.Range(0, instances).Select(i => new NpgsqlConnectionStringBuilder(connectionString)
            {
                MaxPoolSize = poolSize, Timeout = 15, ApplicationName = $"cb13-pool-{poolSize}-{i}"
            }.ConnectionString).ToList();
            var errors = 0;
            var peak = 0;
            using var stop = new CancellationTokenSource();
            var sampler = Task.Run(async () =>
            {
                await using var monitor = new NpgsqlConnection(connectionString);
                await monitor.OpenAsync();
                while (!stop.IsCancellationRequested)
                {
                    var now = await monitor.ExecuteScalarAsync<int>(
                        "SELECT count(*) FROM pg_stat_activity WHERE application_name LIKE 'cb13-pool-%'");
                    peak = Math.Max(peak, now);
                    await Task.Delay(50);
                }
            });
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await Task.WhenAll(pools.SelectMany(pool => Enumerable.Range(0, burstPerInstance).Select(async _ =>
            {
                try
                {
                    await using var connection = new NpgsqlConnection(pool);
                    await connection.OpenAsync();
                    await connection.ExecuteAsync("SELECT pg_sleep(0.3)");
                }
                catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.TooManyConnections)
                {
                    Interlocked.Increment(ref errors);
                }
            })));
            watch.Stop();
            stop.Cancel();
            await sampler;
            foreach (var pool in pools)
            {
                NpgsqlConnection.ClearPool(new NpgsqlConnection(pool));
            }

            await Task.Delay(500);
            return (errors, peak, watch.Elapsed);
        }

        var old = await Burst(100);
        var current = await Burst(40);
        Perf.Check(instances * 40 + 10 <= maxConnections, $"two API instances with pool 40 fit max_connections={maxConnections} with reserve");
        Perf.Check(maxConnections > instances * 100 || old.Errors > 0, "pool 100 per instance hits 53300 too many clients");
        Perf.Check(current.Errors == 0 && current.Peak <= instances * 40, "pool 40 per instance waits instead of failing");
        Console.WriteLine($"  pool budget, {instances} instances x {burstPerInstance} concurrent queries (0.3 s), max_connections={maxConnections}: " +
                          $"pool 100 -> {old.Errors} errors 53300, peak {old.Peak} connections, {Perf.Ms(old.Elapsed)}; " +
                          $"pool 40 -> {current.Errors} errors, peak {current.Peak} connections, {Perf.Ms(current.Elapsed)}");
    }

    /// <summary>Замер старого и нового запроса поочерёдно (прогрев, затем по <see cref="Repeats"/> вызовов)</summary>
    private static async Task<(TimeSpan Before, TimeSpan After)> CompareAsync(PlanCapturingConnection db,
        Func<NpgsqlConnection, Task> legacy, Func<Task> current)
    {
        async Task Legacy()
        {
            await using var connection = await db.CreateConnectionAsync(default);
            await legacy(connection);
        }

        await Legacy();
        await current();
        var before = TimeSpan.Zero;
        var after = TimeSpan.Zero;
        for (var round = 0; round < 3; round++)
        {
            before += await Perf.Measure(async () => { for (var i = 0; i < Repeats / 3; i++) await Legacy(); });
            after += await Perf.Measure(async () => { for (var i = 0; i < Repeats / 3; i++) await current(); });
        }

        return (before, after);
    }

    private static IEnumerable<LeaderboardItemDto> Ordered(IEnumerable<LeaderboardItemDto> items) =>
        items.OrderBy(x => x.Rank).ThenBy(x => x.FullName, StringComparer.Ordinal).ThenBy(x => x.StudentId);

    private static List<string> SeqScans(IReadOnlyList<string> plans) => plans
        .SelectMany(x => x.Split('\n'))
        .Where(x => x.Contains("Seq Scan on ", StringComparison.Ordinal))
        .Select(x => x.Trim()[(x.Trim().IndexOf("Seq Scan on ", StringComparison.Ordinal))..].Split("  ")[0])
        .ToList();
}
