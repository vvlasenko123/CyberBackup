using Application.DTO.Laboratories;
using Dapper;
using Domain.User.Enums;
using Npgsql;

/// <summary>
/// CB-13: запросы лабораторных в том виде, в каком они были до оптимизации (neo/plan @ f1bae55), слово в слово.
/// Нужны только для сверки: новый запрос репозитория на тех же данных обязан вернуть то же самое, и для замера «было»
/// </summary>
static class LegacyLaboratoryQueries
{
    public static async Task<PagedResultDto<GetLaboratoryListItemDto>> StudentLaboratoriesAsync(
        NpgsqlConnection connection, Guid studentId, GetLaboratoryListRequest request)
    {
        const string visibleLaboratories = """
            SELECT lw.id, lw.title, lw.short_description, lw.difficulty, lw.block, lw.max_points, lw.sort_order, lw.deadline_at_utc
            FROM laboratory_works lw
            WHERE lw.is_published = true
              AND lw.delete_date_utc IS NULL
              AND lw.archived_at_utc IS NULL
              AND (NOT lw.restrict_to_groups OR EXISTS (
                  SELECT 1 FROM laboratory_groups lg
                  JOIN user_groups assigned_ug ON assigned_ug.group_id = lg.group_id
                  WHERE lg.laboratory_work_id = lw.id AND assigned_ug.user_id = @StudentId
              ))
              AND (@Block IS NULL OR lw.block = @Block)
              AND (@Difficulty IS NULL OR lw.difficulty = @Difficulty)
              AND (@Search IS NULL OR LOWER(lw.title) LIKE LOWER('%' || @Search || '%'))
              AND (lw.restrict_to_groups OR lw.created_by_teacher_id IN (
                  SELECT tg.teacher_id
                  FROM user_groups ug
                  JOIN teacher_groups tg ON tg.group_id = ug.group_id
                  WHERE ug.user_id = @StudentId
              ))
            """;

        const string laboratoryProgress = """
            SELECT lw.*,
                   GREATEST(COALESCE(r.points, CASE WHEN flag.laboratory_work_id IS NOT NULL THEN lw.max_points - hints.penalty_points ELSE 0 END), 0)::int AS earned_points,
                   CASE
                       WHEN r.status = 4 OR flag.laboratory_work_id IS NOT NULL THEN 3
                       WHEN r.status IN (1, 2) THEN 2
                       WHEN r.status = 3 THEN 4
                       WHEN lp.id IS NOT NULL OR r.id IS NOT NULL OR hints.penalty_points > 0 THEN 1
                       ELSE 0
                   END AS status,
                   flag.laboratory_work_id IS NOT NULL AS flag_submitted
            FROM candidates lw
            LEFT JOIN laboratory_reports r ON r.laboratory_work_id = lw.id AND r.student_id = @StudentId
            LEFT JOIN laboratory_progress lp ON lp.laboratory_work_id = lw.id AND lp.student_id = @StudentId
            CROSS JOIN LATERAL (
                SELECT COALESCE(SUM(h.penalty_points), 0)::int AS penalty_points
                FROM student_laboratory_hints sh
                JOIN laboratory_hints h ON h.id = sh.laboratory_hint_id
                WHERE sh.student_id = @StudentId AND sh.laboratory_work_id = lw.id
            ) hints
            LEFT JOIN (
                SELECT DISTINCT laboratory_work_id
                FROM laboratory_flag_attempts
                WHERE student_id = @StudentId AND is_correct
            ) flag ON flag.laboratory_work_id = lw.id
            """;

        const string page = "ORDER BY sort_order, title, id OFFSET @Offset LIMIT @PageSize";
        const string itemColumns = """
            id AS "Id", title AS "Title", short_description AS "ShortDescription", difficulty AS "Difficulty",
            block AS "Block", max_points AS "MaxPoints", earned_points AS "EarnedPoints", status AS "Status",
            status = 3 AS "IsCompleted",
            CASE status WHEN 3 THEN 100 WHEN 2 THEN 50 WHEN 4 THEN 25 WHEN 1 THEN 10 ELSE 0 END AS "ProgressPercent",
            sort_order AS "SortOrder", deadline_at_utc AS "DeadlineAtUtc", flag_submitted AS "FlagSubmitted"
            """;

        var sql = request.Status is null
            ? $"""
               SELECT COUNT(*) FROM ({visibleLaboratories}) visible;
               WITH candidates AS ({visibleLaboratories} {page}),
                    progress AS ({laboratoryProgress})
               SELECT {itemColumns} FROM progress ORDER BY sort_order, title, id;
               """
            : $"""
               WITH candidates AS ({visibleLaboratories}),
                    progress AS ({laboratoryProgress})
               SELECT COUNT(*) FROM progress WHERE status = @Status;
               WITH candidates AS ({visibleLaboratories}),
                    progress AS ({laboratoryProgress})
               SELECT {itemColumns} FROM progress WHERE status = @Status {page};
               """;

        using var grid = await connection.QueryMultipleAsync(sql, new
        {
            StudentId = studentId,
            request.Block,
            Difficulty = (int?)request.Difficulty,
            Status = (int?)request.Status,
            request.Search,
            Offset = (request.Page - 1) * request.PageSize,
            request.PageSize
        });
        var totalCount = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<GetLaboratoryListItemDto>()).ToList();
        return new PagedResultDto<GetLaboratoryListItemDto>(items, totalCount, request.Page, request.PageSize);
    }

    public static async Task<IReadOnlyList<LeaderboardItemDto>> LeaderboardAsync(NpgsqlConnection connection, Guid studentId)
    {
        const string sql = """
                           WITH group_id_cte AS (
                               SELECT ug.group_id
                               FROM user_groups ug
                               WHERE ug.user_id = @StudentId
                               LIMIT 1
                           ),
                           group_students AS (
                               SELECT u.id, u.full_name
                               FROM users u
                               JOIN user_groups ug ON ug.user_id = u.id
                               JOIN group_id_cte g ON g.group_id = ug.group_id
                               WHERE u.role = 0
                           ),
                           penalties AS (
                               SELECT sh.student_id, sh.laboratory_work_id,
                                      COALESCE(SUM(h.penalty_points), 0)::int AS penalty_pts
                               FROM student_laboratory_hints sh
                               JOIN laboratory_hints h ON h.id = sh.laboratory_hint_id
                               WHERE sh.student_id IN (SELECT id FROM group_students)
                               GROUP BY sh.student_id, sh.laboratory_work_id
                           ),
                           flags AS (
                               SELECT fa.student_id, fa.laboratory_work_id,
                                      BOOL_OR(fa.is_correct) AS is_correct
                               FROM laboratory_flag_attempts fa
                               WHERE fa.student_id IN (SELECT id FROM group_students)
                               GROUP BY fa.student_id, fa.laboratory_work_id
                           ),
                           student_points AS (
                               SELECT
                                   gs.id AS student_id,
                                   gs.full_name,
                                   COALESCE(SUM(
                                       GREATEST(
                                           COALESCE(
                                               CASE WHEN r.status = 4 AND (CASE WHEN lw.restrict_to_groups
                                                   THEN EXISTS (
                                                       SELECT 1 FROM laboratory_groups lg JOIN user_groups aug ON aug.group_id = lg.group_id
                                                       WHERE lg.laboratory_work_id = lw.id AND aug.user_id = gs.id)
                                                   -- L-22: работа «для всех групп» — только если автор ведёт группу студента
                                                   ELSE EXISTS (
                                                       SELECT 1 FROM user_groups aug JOIN teacher_groups tg ON tg.group_id = aug.group_id
                                                       WHERE aug.user_id = gs.id AND tg.teacher_id = lw.created_by_teacher_id)
                                               END) THEN r.points ELSE NULL END,
                                               CASE WHEN COALESCE(f.is_correct, false) AND (CASE WHEN lw.restrict_to_groups
                                                   THEN EXISTS (
                                                       SELECT 1 FROM laboratory_groups lg JOIN user_groups aug ON aug.group_id = lg.group_id
                                                       WHERE lg.laboratory_work_id = lw.id AND aug.user_id = gs.id)
                                                   -- L-22: работа «для всех групп» — только если автор ведёт группу студента
                                                   ELSE EXISTS (
                                                       SELECT 1 FROM user_groups aug JOIN teacher_groups tg ON tg.group_id = aug.group_id
                                                       WHERE aug.user_id = gs.id AND tg.teacher_id = lw.created_by_teacher_id)
                                               END)
                                                    THEN lw.max_points - COALESCE(p.penalty_pts, 0)
                                                    ELSE 0 END
                                           ), 0
                                       )
                                   ), 0)::int AS earned_points
                               FROM group_students gs
                               CROSS JOIN laboratory_works lw
                               LEFT JOIN laboratory_reports r
                                   ON r.laboratory_work_id = lw.id AND r.student_id = gs.id
                               LEFT JOIN penalties p
                                   ON p.student_id = gs.id AND p.laboratory_work_id = lw.id
                               LEFT JOIN flags f
                                   ON f.student_id = gs.id AND f.laboratory_work_id = lw.id
                               WHERE lw.is_published = true AND lw.delete_date_utc IS NULL
                               GROUP BY gs.id, gs.full_name
                           ),
                           ranked AS (
                               SELECT
                                   student_id AS "StudentId",
                                   full_name AS "FullName",
                                   earned_points AS "EarnedPoints",
                                   RANK() OVER (ORDER BY earned_points DESC) AS "Rank",
                                   (student_id = @StudentId) AS "IsCurrentUser"
                               FROM student_points
                           )
                           SELECT *
                           FROM ranked
                           ORDER BY "Rank", "FullName";
                           """;

        return (await connection.QueryAsync<LeaderboardItemDto>(sql, new { StudentId = studentId })).ToList();
    }

    public static async Task<PagedResultDto<TeacherGradebookItemDto>> TeacherGradebookAsync(
        NpgsqlConnection connection, GetTeacherGradebookRequest request, Guid? studentId, Guid teacherId, bool includeAll)
    {
        const string eligibleStudents = """
            SELECT u.id, u.full_name, g.name AS group_name, sgr.attendance_percent,
                   sgr.lessons_attended, sgr.total_lessons, sgr.is_exam_allowed, sgr.has_automatic_grade
            FROM users u
            LEFT JOIN user_groups ug ON ug.user_id = u.id
            LEFT JOIN groups g ON g.id = ug.group_id
            LEFT JOIN student_gradebook_records sgr ON sgr.student_id = u.id
            WHERE u.role = @StudentRole
              AND (@StudentId IS NULL OR u.id = @StudentId)
              AND (@IncludeAll = true OR EXISTS (
                  SELECT 1 FROM teacher_groups tg
                  WHERE tg.teacher_id = @TeacherId AND tg.group_id = ug.group_id
              ))
              AND (@GroupName IS NULL OR g.name = @GroupName)
              AND (@IsExamAllowed IS NULL OR COALESCE(sgr.is_exam_allowed, false) = @IsExamAllowed)
              AND (@Search IS NULL OR LOWER(u.full_name) LIKE LOWER('%' || @Search || '%'))
            """;

        const string sql = $"""
            SELECT COUNT(*) FROM ({eligibleStudents}) eligible;

            WITH eligible AS ({eligibleStudents}),
            page AS (
                -- Пара (user_id, group_id) уникальна (ux_user_groups_user_id_group_id): одна строка на членство,
                -- баллы больше не умножаются на число одинаковых строк user_groups
                SELECT eligible.*
                FROM eligible
                ORDER BY group_name, full_name, id
                OFFSET @Offset LIMIT @PageSize
            )
            SELECT
                p.id AS "StudentId",
                p.full_name AS "FullName",
                p.group_name AS "GroupName",
                COALESCE(p.attendance_percent, 0) AS "AttendancePercent",
                COALESCE(p.lessons_attended, 0) AS "LessonsAttended",
                COALESCE(p.total_lessons, 0) AS "TotalLessons",
                COALESCE(p.is_exam_allowed, false) AS "IsExamAllowed",
                COALESCE(p.has_automatic_grade, false) AS "HasAutomaticGrade",
                COALESCE(totals.points, 0)::int AS "TotalPoints",
                totals.completed::int AS "CompletedLaboratories",
                totals.available AS "TotalLaboratories"
            FROM page p
            CROSS JOIN LATERAL (
                SELECT SUM(r.points) AS points, COUNT(r.student_id) AS completed, COUNT(*)::int AS available
                FROM laboratory_works lw
                LEFT JOIN laboratory_reports r ON r.laboratory_work_id = lw.id
                    AND r.student_id = p.id AND r.status = 4
                WHERE lw.is_published = true AND lw.delete_date_utc IS NULL
                  AND (@IncludeAll = true OR lw.created_by_teacher_id = @TeacherId)
                  AND (NOT lw.restrict_to_groups OR lw.id IN (
                      SELECT lg.laboratory_work_id
                      FROM user_groups aug
                      JOIN laboratory_groups lg ON lg.group_id = aug.group_id
                      WHERE aug.user_id = p.id
                  ))
            ) totals
            ORDER BY p.group_name, p.full_name, p.id;
            """;

        using var grid = await connection.QueryMultipleAsync(sql, new
        {
            StudentRole = (int)UserRole.Student,
            StudentId = studentId,
            request.GroupName,
            request.IsExamAllowed,
            request.Search,
            TeacherId = teacherId,
            IncludeAll = includeAll,
            Offset = (request.Page - 1) * request.PageSize,
            request.PageSize
        });
        var totalCount = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<TeacherGradebookItemDto>()).ToList();
        return new PagedResultDto<TeacherGradebookItemDto>(items, totalCount, request.Page, request.PageSize);
    }
}
