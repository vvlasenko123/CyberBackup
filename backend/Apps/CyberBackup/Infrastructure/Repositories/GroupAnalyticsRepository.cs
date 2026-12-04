using Application.Abstractions.Services.Analytics.Contracts;
using Application.DTO.Analytics;
using Dapper;
using Domain.Laboratories.Enums;
using Domain.User.Enums;
using Infrastructure.Database.Connection.Contracts;

namespace Infrastructure.Repositories;

/// <summary>
/// SQL аналитики группы (CB-22). Все агрегаты считаются в PostgreSQL одним пакетом из четырёх команд
/// (один round trip); строки отчётов и попыток в память не загружаются.
/// Доступ проверяется в общей части <see cref="Scope"/>: без строки в <c>grp</c> все команды пусты.
/// </summary>
public static class GroupAnalyticsSql
{
    /// <summary>Наибольшее число работ в ответе; полное число — в сводке.</summary>
    public const int MaxLaboratories = 100;

    /// <summary>
    /// Группа (с проверкой, что её ведёт преподаватель), её студенты и работы — по тем же правилам, что ведомость:
    /// опубликованные неудалённые работы преподавателя (администратор — все), назначенные группе или без ограничения групп.
    /// Индексы: groups_pkey, teacher_groups_pkey (teacher_id, group_id), ix_user_groups_group_id_user_id,
    /// users_pkey, ix_laboratory_works_created_by_teacher_id, laboratory_groups_pkey (laboratory_work_id, group_id).
    /// </summary>
    public const string Scope = """
        grp AS (
            SELECT g.id, g.name
            FROM groups g
            WHERE g.id = @GroupId
              AND (@IncludeAll OR EXISTS (
                  -- По параметрам, а не по g.id: одна проверка по первичному ключу вместо просмотра групп преподавателя
                  SELECT 1 FROM teacher_groups tg
                  WHERE tg.teacher_id = @TeacherId AND tg.group_id = @GroupId
              ))
        ),
        students AS (
            SELECT DISTINCT ug.user_id AS id
            FROM grp
            JOIN user_groups ug ON ug.group_id = grp.id
            JOIN users u ON u.id = ug.user_id AND u.role = @StudentRole
        ),
        labs AS (
            SELECT lw.id, lw.title, lw.block, lw.max_points, lw.has_flag, lw.deadline_at_utc
            FROM grp
            JOIN laboratory_works lw ON lw.is_published AND lw.delete_date_utc IS NULL
            WHERE (@IncludeAll OR lw.created_by_teacher_id = @TeacherId)
              AND (NOT lw.restrict_to_groups OR EXISTS (
                  SELECT 1 FROM laboratory_groups lg
                  WHERE lg.laboratory_work_id = lw.id AND lg.group_id = grp.id
              ))
        ),
        student_points AS (
            -- Суммарный балл студента — как в ведомости: баллы принятых отчётов по работам группы
            SELECT s.id,
                   COALESCE(SUM(r.points) FILTER (WHERE r.status = @Accepted), 0) AS points,
                   COUNT(r.id) FILTER (WHERE r.status = @Accepted) AS accepted
            FROM students s
            LEFT JOIN (laboratory_reports r JOIN labs l ON l.id = r.laboratory_work_id) ON r.student_id = s.id
            GROUP BY s.id
        )
        """;

    /// <summary>
    /// Сводка на текущий момент. Нет строки — группа не найдена или чужая.
    /// Индексы: ux_laboratory_reports_student_id_laboratory_work_id,
    /// ix_student_gradebook_records_student_attendance (покрывающий, index-only scan).
    /// </summary>
    public const string Summary = $"""
        WITH {Scope},
        attendance AS (
            SELECT COALESCE(SUM(sgr.lessons_attended), 0) AS attended,
                   COALESCE(SUM(sgr.total_lessons), 0) AS planned,
                   COUNT(*) FILTER (WHERE sgr.total_lessons > 0) AS with_data,
                   COUNT(*) FILTER (WHERE sgr.is_exam_allowed) AS exam_allowed
            FROM students s
            JOIN student_gradebook_records sgr ON sgr.student_id = s.id
        ),
        totals AS (
            SELECT (SELECT COUNT(*) FROM students) AS student_count,
                   (SELECT COUNT(*) FROM labs) AS lab_count,
                   (SELECT COALESCE(SUM(max_points), 0) FROM labs) AS max_points,
                   (SELECT AVG(points) FROM student_points) AS avg_points,
                   (SELECT COALESCE(SUM(accepted), 0) FROM student_points) AS accepted
        )
        SELECT
            grp.id AS "GroupId",
            grp.name AS "GroupName",
            t.student_count::int AS "StudentCount",
            t.lab_count::int AS "LaboratoryCount",
            t.max_points::int AS "MaxPossiblePoints",
            ROUND(t.avg_points, 2) AS "AveragePoints",
            CASE WHEN t.student_count > 0 AND t.lab_count > 0
                 THEN ROUND(100.0 * t.accepted / (t.student_count * t.lab_count), 1) END AS "CompletionPercent",
            a.exam_allowed::int AS "ExamAllowedCount",
            a.attended::int AS "LessonsAttended",
            a.planned::int AS "TotalLessons",
            -- Посещённые / плановые; при нуле плановых — нет данных
            CASE WHEN a.planned > 0 THEN ROUND(100.0 * a.attended / a.planned, 1) END AS "AttendancePercent",
            a.with_data::int AS "StudentsWithAttendance"
        FROM grp
        CROSS JOIN totals t
        CROSS JOIN attendance a;
        """;

    /// <summary>
    /// Распределение суммарных баллов: до 5 корзин равной ширины от 0 до суммы максимальных баллов работ.
    /// Индексы — как у сводки (student_points).
    /// </summary>
    public const string Distribution = $"""
        WITH {Scope},
        bounds AS (
            SELECT COALESCE(SUM(max_points), 0)::int AS max_points FROM labs
        ),
        shape AS (
            SELECT max_points, CASE WHEN max_points > 0 THEN LEAST(5, max_points) ELSE 1 END AS n FROM bounds
        ),
        bucketed AS (
            SELECT CASE WHEN sh.max_points > 0
                        THEN LEAST(GREATEST(FLOOR(p.points * sh.n::numeric / sh.max_points), 0), sh.n - 1)::int
                        ELSE 0 END AS bucket
            FROM student_points p
            CROSS JOIN shape sh
        ),
        counts AS (
            SELECT bucket, COUNT(*) AS n FROM bucketed GROUP BY bucket
        )
        SELECT
            CEIL(i * sh.max_points::numeric / sh.n)::int AS "From",
            CASE WHEN i = sh.n - 1 THEN sh.max_points
                 ELSE CEIL((i + 1) * sh.max_points::numeric / sh.n)::int - 1 END AS "To",
            COALESCE(c.n, 0)::int AS "StudentCount"
        FROM shape sh
        CROSS JOIN generate_series(0, sh.n - 1) AS i
        LEFT JOIN counts c ON c.bucket = i
        WHERE EXISTS (SELECT 1 FROM grp)
        ORDER BY i;
        """;

    /// <summary>
    /// Динамика по неделям (с понедельника, UTC) за период: загруженные версии отчётов, принятые и возвращённые
    /// на доработку (по дате проверки), впервые верно сданные флаги.
    /// Индексы: ux_laboratory_reports_student_id_laboratory_work_id,
    /// ux_laboratory_report_versions_report_id_version_number (laboratory_report_id, …),
    /// ix_laboratory_flag_attempts_correct_student_work (частичный, WHERE is_correct).
    /// </summary>
    public const string Weekly = $"""
        WITH {Scope},
        versions AS (
            SELECT v.create_date_utc, v.checked_date_utc, v.status
            FROM students s
            JOIN laboratory_reports r ON r.student_id = s.id
            JOIN labs l ON l.id = r.laboratory_work_id
            JOIN laboratory_report_versions v ON v.laboratory_report_id = r.id
        ),
        weeks AS (
            SELECT generate_series(
                       date_trunc('week', @FromUtc AT TIME ZONE 'UTC'),
                       date_trunc('week', (@ToUtcExclusive AT TIME ZONE 'UTC') - interval '1 day'),
                       interval '1 week') AS week_start
        ),
        submitted AS (
            SELECT date_trunc('week', create_date_utc AT TIME ZONE 'UTC') AS week_start, COUNT(*) AS n
            FROM versions
            WHERE create_date_utc >= @FromUtc AND create_date_utc < @ToUtcExclusive
            GROUP BY 1
        ),
        reviewed AS (
            SELECT date_trunc('week', checked_date_utc AT TIME ZONE 'UTC') AS week_start,
                   COUNT(*) FILTER (WHERE status = @Accepted) AS accepted,
                   COUNT(*) FILTER (WHERE status = @RevisionRequired) AS revision
            FROM versions
            WHERE checked_date_utc >= @FromUtc AND checked_date_utc < @ToUtcExclusive
            GROUP BY 1
        ),
        first_solved AS (
            SELECT MIN(fa.create_date_utc) AS solved_at
            FROM students s
            JOIN laboratory_flag_attempts fa ON fa.student_id = s.id AND fa.is_correct
            JOIN labs l ON l.id = fa.laboratory_work_id
            GROUP BY fa.student_id, fa.laboratory_work_id
        ),
        solved AS (
            SELECT date_trunc('week', solved_at AT TIME ZONE 'UTC') AS week_start, COUNT(*) AS n
            FROM first_solved
            WHERE solved_at >= @FromUtc AND solved_at < @ToUtcExclusive
            GROUP BY 1
        )
        SELECT
            w.week_start AS "WeekStart",
            COALESCE(sb.n, 0)::int AS "Submitted",
            COALESCE(rv.accepted, 0)::int AS "Accepted",
            COALESCE(rv.revision, 0)::int AS "RevisionRequested",
            COALESCE(fs.n, 0)::int AS "FlagsSolved"
        FROM weeks w
        LEFT JOIN submitted sb ON sb.week_start = w.week_start
        LEFT JOIN reviewed rv ON rv.week_start = w.week_start
        LEFT JOIN solved fs ON fs.week_start = w.week_start
        WHERE EXISTS (SELECT 1 FROM grp)
        ORDER BY w.week_start;
        """;

    /// <summary>
    /// Показатели работ группы, сначала проблемные: наименьшая доля сдачи, затем наибольшее среднее число попыток
    /// флага, затем больше отчётов на доработке.
    /// Индексы: ux_laboratory_reports_student_id_laboratory_work_id,
    /// ux_laboratory_report_versions_report_id_version_number,
    /// ix_laboratory_flag_attempts_student_id_laboratory_work_id,
    /// ix_student_laboratory_hints_student_id_laboratory_work_id.
    /// </summary>
    public const string Laboratories = $"""
        WITH {Scope},
        student_count AS (
            SELECT COUNT(*) AS n FROM students
        ),
        reports AS (
            SELECT r.laboratory_work_id AS lab_id,
                   COUNT(*) FILTER (WHERE r.status = @Accepted) AS accepted,
                   COUNT(*) FILTER (WHERE r.status <> @NotSubmitted) AS submitted,
                   COUNT(*) FILTER (WHERE r.status = @RevisionRequired) AS revision_now,
                   AVG(r.points) FILTER (WHERE r.status = @Accepted) AS avg_points
            FROM students s
            JOIN laboratory_reports r ON r.student_id = s.id
            JOIN labs l ON l.id = r.laboratory_work_id
            GROUP BY r.laboratory_work_id
        ),
        rounds AS (
            SELECT r.laboratory_work_id AS lab_id, COUNT(*) AS n
            FROM students s
            JOIN laboratory_reports r ON r.student_id = s.id
            JOIN labs l ON l.id = r.laboratory_work_id
            JOIN laboratory_report_versions v ON v.laboratory_report_id = r.id AND v.status = @RevisionRequired
            GROUP BY r.laboratory_work_id
        ),
        flags AS (
            SELECT fa.laboratory_work_id AS lab_id,
                   COUNT(*) AS attempts,
                   COUNT(DISTINCT fa.student_id) AS students,
                   COUNT(DISTINCT fa.student_id) FILTER (WHERE fa.is_correct) AS solved
            FROM students s
            JOIN laboratory_flag_attempts fa ON fa.student_id = s.id
            JOIN labs l ON l.id = fa.laboratory_work_id
            GROUP BY fa.laboratory_work_id
        ),
        hints AS (
            SELECT sh.laboratory_work_id AS lab_id, COUNT(*) AS opens, COUNT(DISTINCT sh.student_id) AS students
            FROM students s
            JOIN student_laboratory_hints sh ON sh.student_id = s.id
            JOIN labs l ON l.id = sh.laboratory_work_id
            GROUP BY sh.laboratory_work_id
        ),
        lab_rows AS (
            SELECT l.id, l.title, l.block, l.max_points, l.has_flag, l.deadline_at_utc,
                   COALESCE(rp.accepted, 0) AS accepted,
                   COALESCE(rp.submitted, 0) AS submitted,
                   CASE WHEN sc.n > 0 THEN ROUND(100.0 * COALESCE(rp.accepted, 0) / sc.n, 1) END AS completion,
                   ROUND(rp.avg_points, 2) AS avg_points,
                   COALESCE(rp.revision_now, 0) AS revision_now,
                   COALESCE(rd.n, 0) AS revision_rounds,
                   COALESCE(f.attempts, 0) AS attempts,
                   CASE WHEN f.students > 0 THEN ROUND(f.attempts::numeric / f.students, 2) END AS avg_attempts,
                   COALESCE(f.solved, 0) AS solved,
                   COALESCE(h.opens, 0) AS hint_opens,
                   COALESCE(h.students, 0) AS hint_students
            FROM labs l
            CROSS JOIN student_count sc
            LEFT JOIN reports rp ON rp.lab_id = l.id
            LEFT JOIN rounds rd ON rd.lab_id = l.id
            LEFT JOIN flags f ON f.lab_id = l.id
            LEFT JOIN hints h ON h.lab_id = l.id
        )
        SELECT
            id AS "LaboratoryId",
            title AS "Title",
            block AS "Block",
            max_points AS "MaxPoints",
            has_flag AS "HasFlag",
            deadline_at_utc AS "DeadlineAtUtc",
            accepted::int AS "AcceptedCount",
            submitted::int AS "SubmittedCount",
            completion AS "CompletionPercent",
            avg_points AS "AveragePoints",
            revision_now::int AS "RevisionRequiredCount",
            revision_rounds::int AS "RevisionRoundCount",
            attempts::int AS "FlagAttemptCount",
            avg_attempts AS "AverageFlagAttempts",
            solved::int AS "FlagSolvedCount",
            hint_opens::int AS "HintOpenCount",
            hint_students::int AS "HintStudentCount"
        FROM lab_rows
        ORDER BY completion ASC NULLS LAST, avg_attempts DESC NULLS LAST, revision_now DESC, title, id
        LIMIT @MaxLaboratories;
        """;

    /// <summary>Параметры всех команд пакета.</summary>
    public static object Parameters(Guid groupId, AnalyticsPeriod period, Guid teacherId, bool includeAll) => new
    {
        GroupId = groupId,
        TeacherId = teacherId,
        IncludeAll = includeAll,
        StudentRole = (int)UserRole.Student,
        NotSubmitted = (int)LaboratoryReportStatus.NotSubmitted,
        Accepted = (int)LaboratoryReportStatus.Accepted,
        RevisionRequired = (int)LaboratoryReportStatus.RevisionRequired,
        period.FromUtc,
        period.ToUtcExclusive,
        MaxLaboratories
    };
}

/// <inheritdoc />
public sealed class GroupAnalyticsRepository(IAsyncDbConnection connection) : IGroupAnalyticsRepository
{
    private const string Batch = GroupAnalyticsSql.Summary + "\n" + GroupAnalyticsSql.Distribution + "\n"
                                 + GroupAnalyticsSql.Weekly + "\n" + GroupAnalyticsSql.Laboratories;

    /// <inheritdoc />
    public async Task<GroupAnalyticsResponse?> GetGroupAnalyticsAsync(
        Guid groupId,
        AnalyticsPeriod period,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken)
    {
        await using var db = await connection.CreateConnectionAsync(cancellationToken);
        using var grid = await db.QueryMultipleAsync(new CommandDefinition(
            Batch,
            GroupAnalyticsSql.Parameters(groupId, period, teacherId, includeAll),
            cancellationToken: cancellationToken));

        var summary = await grid.ReadSingleOrDefaultAsync<SummaryRow>();
        var distribution = (await grid.ReadAsync<ScoreBucketDto>()).ToList();
        var weekly = (await grid.ReadAsync<WeeklyRow>())
            .Select(x => new WeeklyActivityDto
            {
                WeekStart = DateOnly.FromDateTime(x.WeekStart),
                Submitted = x.Submitted,
                Accepted = x.Accepted,
                RevisionRequested = x.RevisionRequested,
                FlagsSolved = x.FlagsSolved
            })
            .ToList();
        var laboratories = (await grid.ReadAsync<LaboratoryAnalyticsDto>()).ToList();

        if (summary is null)
        {
            return null;
        }

        var result = new GroupAnalyticsResponse
        {
            GroupId = summary.GroupId,
            GroupName = summary.GroupName,
            From = period.From,
            To = period.To,
            Summary = new GroupAnalyticsSummaryDto
            {
                StudentCount = summary.StudentCount,
                LaboratoryCount = summary.LaboratoryCount,
                MaxPossiblePoints = summary.MaxPossiblePoints,
                AveragePoints = summary.AveragePoints,
                CompletionPercent = summary.CompletionPercent,
                ExamAllowedCount = summary.ExamAllowedCount,
                LessonsAttended = summary.LessonsAttended,
                TotalLessons = summary.TotalLessons,
                AttendancePercent = summary.AttendancePercent,
                StudentsWithAttendance = summary.StudentsWithAttendance
            },
            Distribution = distribution,
            Weekly = weekly,
            Laboratories = laboratories
        };

        return result;
    }

    private sealed record SummaryRow
    {
        public Guid GroupId { get; init; }
        public string GroupName { get; init; } = string.Empty;
        public int StudentCount { get; init; }
        public int LaboratoryCount { get; init; }
        public int MaxPossiblePoints { get; init; }
        public decimal? AveragePoints { get; init; }
        public decimal? CompletionPercent { get; init; }
        public int ExamAllowedCount { get; init; }
        public int LessonsAttended { get; init; }
        public int TotalLessons { get; init; }
        public decimal? AttendancePercent { get; init; }
        public int StudentsWithAttendance { get; init; }
    }

    private sealed record WeeklyRow
    {
        public DateTime WeekStart { get; init; }
        public int Submitted { get; init; }
        public int Accepted { get; init; }
        public int RevisionRequested { get; init; }
        public int FlagsSolved { get; init; }
    }
}
