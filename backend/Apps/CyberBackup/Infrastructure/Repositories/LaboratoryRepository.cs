using Infrastructure.Exceptions;
using Application.Abstractions.Services.Laboratories;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.DTO.Laboratories;
using Dapper;
using Domain.Laboratories.Enums;
using Domain.User.Enums;
using Infrastructure.Database.Connection.Contracts;

namespace Infrastructure.Repositories;

/// <inheritdoc />
public sealed class LaboratoryRepository : ILaboratoryRepository
{
    private readonly IAsyncDbConnection _connection;

    public LaboratoryRepository(IAsyncDbConnection connection)
    {
        _connection = connection;
    }

    private static async Task SaveGroupsAsync(System.Data.Common.DbConnection connection,
        System.Data.Common.DbTransaction transaction, Guid laboratoryId, IReadOnlyCollection<Guid>? groupIds,
        CancellationToken cancellationToken)
    {
        var ids = groupIds?.Distinct().ToArray() ?? [];
        await connection.ExecuteAsync(new CommandDefinition("""
            UPDATE laboratory_works SET restrict_to_groups = @Restricted WHERE id = @LaboratoryId;
            DELETE FROM laboratory_groups WHERE laboratory_work_id = @LaboratoryId;
            INSERT INTO laboratory_groups (laboratory_work_id, group_id)
                SELECT @LaboratoryId, unnest(@GroupIds);
            """, new { LaboratoryId = laboratoryId, Restricted = ids.Length > 0, GroupIds = ids }, transaction, cancellationToken: cancellationToken));
    }

    public Task<bool> CanAccessLaboratoryAsync(Guid studentId, Guid laboratoryId, CancellationToken cancellationToken)
        => _connection.QueryFirstOrDefaultAsync<bool>("""
            SELECT EXISTS (
                SELECT 1 FROM laboratory_works lw
                WHERE lw.id = @LaboratoryId AND lw.is_published AND lw.delete_date_utc IS NULL AND lw.archived_at_utc IS NULL
                  AND (NOT lw.restrict_to_groups OR EXISTS (
                      SELECT 1 FROM laboratory_groups lg JOIN user_groups ug ON ug.group_id = lg.group_id
                      WHERE lg.laboratory_work_id = lw.id AND ug.user_id = @StudentId
                  ))
            );
            """, new { StudentId = studentId, LaboratoryId = laboratoryId }, cancellationToken);

    public Task<IReadOnlyCollection<Guid>> GetStudentIdsForLaboratoryAsync(Guid laboratoryId, Guid teacherId, CancellationToken cancellationToken)
        => _connection.QueryAsync<Guid>("""
            SELECT DISTINCT ug.user_id
            FROM user_groups ug
            JOIN users u ON u.id = ug.user_id AND u.role = @StudentRole
            JOIN laboratory_works lw ON lw.id = @LaboratoryId
            WHERE (lw.restrict_to_groups AND EXISTS (
                SELECT 1 FROM laboratory_groups lg WHERE lg.laboratory_work_id = lw.id AND lg.group_id = ug.group_id
            )) OR (NOT lw.restrict_to_groups AND EXISTS (
                SELECT 1 FROM teacher_groups tg WHERE tg.teacher_id = @TeacherId AND tg.group_id = ug.group_id
            ));
            """, new { LaboratoryId = laboratoryId, TeacherId = teacherId, StudentRole = (int)UserRole.Student }, cancellationToken);

    /// <inheritdoc />
    public async Task<PagedResultDto<GetLaboratoryListItemDto>> GetStudentLaboratoriesAsync(
        Guid studentId,
        GetLaboratoryListRequest request,
        CancellationToken cancellationToken)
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

        // CB-13: фильтр видимости планируется и выполняется один раз — общее число строк считает оконный
        // COUNT(*) OVER () до OFFSET/LIMIT, а не отдельный SELECT COUNT(*) с тем же фильтром
        var sql = request.Status is null
            ? $"""
               WITH candidates AS (
                    SELECT visible.*, COUNT(*) OVER () AS total_count
                    FROM ({visibleLaboratories}) visible
                    {page}
               ),
               progress AS ({laboratoryProgress})
               SELECT {itemColumns}, total_count AS "TotalCount" FROM progress ORDER BY sort_order, title, id;
               """
            : $"""
               WITH candidates AS ({visibleLaboratories}),
                    progress AS ({laboratoryProgress}),
                    filtered AS (SELECT progress.*, COUNT(*) OVER () AS total_count FROM progress WHERE status = @Status)
               SELECT {itemColumns}, total_count AS "TotalCount" FROM filtered {page};
               """;

        var parameters = new
        {
            StudentId = studentId,
            request.Block,
            Difficulty = (int?)request.Difficulty,
            Status = (int?)request.Status,
            request.Search,
            Offset = (request.Page - 1) * request.PageSize,
            request.PageSize
        };

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        var rows = (await connection.QueryAsync<GetLaboratoryListItemDto, long, (GetLaboratoryListItemDto Item, long Total)>(
            new CommandDefinition(sql, parameters, cancellationToken: cancellationToken),
            (item, total) => (item, total),
            splitOn: "TotalCount")).ToList();

        var totalCount = rows.Count > 0 ? (int)rows[0].Total : 0;
        if (rows.Count == 0 && parameters.Offset > 0)
        {
            // Страница за концом списка: строк нет, а общее число нужно прежнее — редкий случай, отдельный счёт
            var countSql = request.Status is null
                ? $"SELECT COUNT(*) FROM ({visibleLaboratories}) visible"
                : $"""
                   WITH candidates AS ({visibleLaboratories}), progress AS ({laboratoryProgress})
                   SELECT COUNT(*) FROM progress WHERE status = @Status
                   """;
            totalCount = await connection.ExecuteScalarAsync<int>(
                new CommandDefinition(countSql, parameters, cancellationToken: cancellationToken));
        }

        var items = rows
            .Select(x => x.Item with
            {
                DifficultyName = GetDifficultyName(x.Item.Difficulty),
                StatusName = GetStudentStatusName(x.Item.Status)
            })
            .ToList();

        return new PagedResultDto<GetLaboratoryListItemDto>(items, totalCount, request.Page, request.PageSize);
    }

    /// <inheritdoc />
    public async Task<GetLaboratoryDetailsResponse?> GetStudentLaboratoryDetailsAsync(
        Guid studentId,
        Guid laboratoryId,
        CancellationToken cancellationToken)
    {
        const string laboratorySql = """
                                     WITH penalties AS (
                                         SELECT COALESCE(SUM(h.penalty_points), 0)::int AS penalty_points
                                         FROM student_laboratory_hints sh
                                         JOIN laboratory_hints h ON h.id = sh.laboratory_hint_id
                                         WHERE sh.student_id = @StudentId AND sh.laboratory_work_id = @LaboratoryId
                                     ),
                                     flags AS (
                                         SELECT BOOL_OR(is_correct) AS is_correct
                                         FROM laboratory_flag_attempts
                                         WHERE student_id = @StudentId AND laboratory_work_id = @LaboratoryId
                                     )
                                     SELECT
                                         lw.id AS "Id",
                                         lw.title AS "Title",
                                         lw.short_description AS "ShortDescription",
                                         lw.description AS "Description",
                                         lw.narrative AS "Narrative",
                                         lw.goal AS "Goal",
                                         lw.environment_url AS "EnvironmentUrl",
                                         lw.credentials AS "Credentials",
                                         lw.difficulty AS "Difficulty",
                                         lw.block AS "Block",
                                         lw.max_points AS "MaxPoints",
                                         GREATEST(COALESCE(r.points, CASE WHEN COALESCE(f.is_correct, false) THEN lw.max_points - COALESCE(p.penalty_points, 0) ELSE 0 END), 0)::int AS "EarnedPoints",
                                         lw.has_flag AS "HasFlag",
                                         COALESCE(f.is_correct, false) AS "FlagAlreadySubmitted",
                                         lw.flag_mode AS "FlagMode",
                                         CASE WHEN lw.flag_mode = 1 THEN lw.flag_template END AS "FlagTemplate",
                                         COALESCE(r.status, 0) AS "ReportStatus",
                                         CASE
                                             WHEN r.id IS NULL THEN true
                                             WHEN r.status IN (1, 2, 4) THEN false
                                             WHEN r.allow_resubmit = true THEN true
                                             ELSE false
                                         END AS "AllowReportUpload",
                                         COALESCE(r.allow_resubmit, false) AS "CanResubmitReport",
                                         lw.deadline_at_utc AS "DeadlineAtUtc"
                                     FROM laboratory_works lw
                                     LEFT JOIN laboratory_reports r ON r.laboratory_work_id = lw.id AND r.student_id = @StudentId
                                     LEFT JOIN penalties p ON true
                                     LEFT JOIN flags f ON true
                                     WHERE lw.id = @LaboratoryId
                                       AND lw.is_published = true
                                       AND lw.delete_date_utc IS NULL
                                       AND lw.archived_at_utc IS NULL
                                       AND (NOT lw.restrict_to_groups OR EXISTS (
                                           SELECT 1 FROM laboratory_groups lg
                                           JOIN user_groups assigned_ug ON assigned_ug.group_id = lg.group_id
                                           WHERE lg.laboratory_work_id = lw.id AND assigned_ug.user_id = @StudentId
                                       ))
                                     LIMIT 1;
                                     """;

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        var laboratory = await connection.QueryFirstOrDefaultAsync<GetLaboratoryDetailsResponse>(
            new CommandDefinition(laboratorySql,
            new { StudentId = studentId, LaboratoryId = laboratoryId }, cancellationToken: cancellationToken));

        if (laboratory is null)
        {
            return null;
        }

        await EnsureProgressStartedAsync(connection, studentId, laboratoryId, null, cancellationToken);

        var hints = await connection.QueryAsync<LaboratoryHintDto>(
            new CommandDefinition("""
            SELECT
                h.id AS "Id",
                h.order_number AS "OrderNumber",
                h.title AS "Title",
                h.penalty_points AS "PenaltyPoints",
                CASE WHEN sh.id IS NULL THEN false ELSE true END AS "IsOpened",
                CASE WHEN sh.id IS NULL THEN NULL ELSE h.text END AS "Text"
            FROM laboratory_hints h
            LEFT JOIN student_laboratory_hints sh ON sh.laboratory_hint_id = h.id AND sh.student_id = @StudentId
            WHERE h.laboratory_work_id = @LaboratoryId
            ORDER BY h.order_number;
            """,
            new { StudentId = studentId, LaboratoryId = laboratoryId }, cancellationToken: cancellationToken));

        var report = await GetMyReportInternalAsync(connection, studentId, laboratoryId, cancellationToken);

        return laboratory with
        {
            DifficultyName = GetDifficultyName(laboratory.Difficulty),
            Hints = hints.ToList(),
            Report = report
        };
    }

    /// <inheritdoc />
    public async Task<OpenLaboratoryHintResponse?> OpenHintAsync(
        Guid studentId,
        Guid laboratoryId,
        Guid hintId,
        CancellationToken cancellationToken)
    {
        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var hint = await connection.QueryFirstOrDefaultAsync<LaboratoryHintDto>(
            new CommandDefinition("""
            SELECT
                h.id AS "Id",
                h.order_number AS "OrderNumber",
                h.title AS "Title",
                h.penalty_points AS "PenaltyPoints",
                false AS "IsOpened",
                h.text AS "Text"
            FROM laboratory_hints h
            JOIN laboratory_works lw ON lw.id = h.laboratory_work_id
            WHERE h.id = @HintId
              AND h.laboratory_work_id = @LaboratoryId
              AND lw.is_published = true
              AND lw.delete_date_utc IS NULL
              AND lw.archived_at_utc IS NULL
              AND (NOT lw.restrict_to_groups OR EXISTS (
                  SELECT 1 FROM laboratory_groups lg
                  JOIN user_groups assigned_ug ON assigned_ug.group_id = lg.group_id
                  WHERE lg.laboratory_work_id = lw.id AND assigned_ug.user_id = @StudentId
              ))
            LIMIT 1;
            """,
            new { HintId = hintId, LaboratoryId = laboratoryId, StudentId = studentId },
            transaction, cancellationToken: cancellationToken));

        if (hint is null)
        {
            return null;
        }

        await EnsureProgressStartedAsync(connection, studentId, laboratoryId, transaction, cancellationToken);

        await connection.ExecuteAsync(
            new CommandDefinition("""
            INSERT INTO student_laboratory_hints (id, student_id, laboratory_work_id, laboratory_hint_id, open_date_utc)
            VALUES (@Id, @StudentId, @LaboratoryId, @HintId, @OpenDateUtc)
            ON CONFLICT (student_id, laboratory_hint_id) DO NOTHING;
            """,
            new
            {
                Id = UUIDNext.Uuid.NewSequential(),
                StudentId = studentId,
                LaboratoryId = laboratoryId,
                HintId = hintId,
                OpenDateUtc = DateTimeOffset.UtcNow
            },
            transaction, cancellationToken: cancellationToken));

        var penalty = await connection.QuerySingleAsync<(int TotalPenaltyPoints, int AvailablePoints)>(
            new CommandDefinition("""
            SELECT
                COALESCE(SUM(h.penalty_points), 0)::int AS "TotalPenaltyPoints",
                GREATEST(lw.max_points - COALESCE(SUM(h.penalty_points), 0), 0)::int AS "AvailablePoints"
            FROM laboratory_works lw
            LEFT JOIN student_laboratory_hints sh ON sh.laboratory_work_id = lw.id AND sh.student_id = @StudentId
            LEFT JOIN laboratory_hints h ON h.id = sh.laboratory_hint_id
            WHERE lw.id = @LaboratoryId
            GROUP BY lw.max_points;
            """,
            new { StudentId = studentId, LaboratoryId = laboratoryId },
            transaction, cancellationToken: cancellationToken));

        await transaction.CommitAsync(cancellationToken);

        return new OpenLaboratoryHintResponse
        {
            HintId = hint.Id,
            OrderNumber = hint.OrderNumber,
            Text = hint.Text ?? string.Empty,
            PenaltyPoints = hint.PenaltyPoints,
            TotalPenaltyPoints = penalty.TotalPenaltyPoints,
            AvailablePoints = penalty.AvailablePoints
        };
    }

    /// <summary>
    /// Верный флаг когда-либо сдан и последние неверные попытки в окне (не больше лимита), от новых к старым
    /// </summary>
    private const string FlagAttemptHistorySql = """
                                                 SELECT EXISTS (
                                                     SELECT 1
                                                     FROM laboratory_flag_attempts
                                                     WHERE student_id = @StudentId
                                                       AND laboratory_work_id = @LaboratoryId
                                                       AND is_correct
                                                 );

                                                 SELECT create_date_utc
                                                 FROM laboratory_flag_attempts
                                                 WHERE student_id = @StudentId
                                                   AND laboratory_work_id = @LaboratoryId
                                                   AND NOT is_correct
                                                   AND create_date_utc > @SinceUtc
                                                 ORDER BY create_date_utc DESC
                                                 LIMIT @Take;
                                                 """;

    /// <inheritdoc />
    public async Task<FlagAttemptHistory> GetFlagAttemptHistoryAsync(
        Guid studentId,
        Guid laboratoryId,
        FlagAttemptWindow window,
        CancellationToken cancellationToken)
    {
        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        using var grid = await connection.QueryMultipleAsync(new CommandDefinition(
            FlagAttemptHistorySql,
            new
            {
                StudentId = studentId,
                LaboratoryId = laboratoryId,
                window.SinceUtc,
                Take = window.MaxFailedAttempts
            },
            cancellationToken: cancellationToken));

        var result = await ReadFlagAttemptHistoryAsync(grid);

        return result;
    }

    /// <inheritdoc />
    public async Task<FlagAttemptRecordResult> SubmitFlagAttemptAsync(
        Guid studentId,
        Guid laboratoryId,
        FlagAttemptRecord attempt,
        FlagAttemptWindow window,
        CancellationToken cancellationToken)
    {
        // Один пакет — один round trip и одна неявная транзакция. Первая команда берёт блокировку пары
        // «студент — работа» до конца транзакции; каждая следующая команда видит снимок, сделанный уже
        // после блокировки, поэтому параллельный запрос той же пары читает историю только после фиксации
        // предыдущего. Попытка вставляется, только если флаг уже сдан или неверных попыток в окне меньше
        // лимита; остальные команды выполняются, только если строка попытки появилась.
        // Индексы: ix_laboratory_flag_attempts_failed_student_work_date (неверные в окне),
        // ix_laboratory_flag_attempts_correct_student_work (сдан ли флаг), первичный ключ (id попытки)
        const string sql = $$"""
                           SELECT pg_advisory_xact_lock(hashtextextended(@LockKey, 0));

                           {{FlagAttemptHistorySql}}

                           INSERT INTO laboratory_flag_attempts (
                               id, student_id, laboratory_work_id, submitted_flag_hash,
                               submitted_flag_masked, is_correct, create_date_utc, foreign_flag_owner_id
                           )
                           SELECT
                               @Id, @StudentId, @LaboratoryId, @SubmittedFlagHash,
                               @SubmittedFlagMasked, @IsCorrect, @CreateDateUtc, @ForeignFlagOwnerId
                           WHERE EXISTS (
                                     SELECT 1
                                     FROM laboratory_flag_attempts
                                     WHERE student_id = @StudentId
                                       AND laboratory_work_id = @LaboratoryId
                                       AND is_correct
                                 )
                              OR (
                                     SELECT COUNT(*)
                                     FROM (
                                         SELECT 1
                                         FROM laboratory_flag_attempts
                                         WHERE student_id = @StudentId
                                           AND laboratory_work_id = @LaboratoryId
                                           AND NOT is_correct
                                           AND create_date_utc > @SinceUtc
                                         LIMIT @Take
                                     ) recent
                                 ) < @Take;

                           INSERT INTO laboratory_progress (
                               id, laboratory_work_id, student_id, status, started_at_utc, completed_at_utc
                           )
                           SELECT @ProgressId, @LaboratoryId, @StudentId, @InProgressStatus, @CreateDateUtc, NULL
                           WHERE EXISTS (SELECT 1 FROM laboratory_flag_attempts WHERE id = @Id)
                           ON CONFLICT (laboratory_work_id, student_id) DO NOTHING;

                           UPDATE laboratory_progress
                           SET status = @CompletedStatus,
                               completed_at_utc = @CreateDateUtc
                           WHERE laboratory_work_id = @LaboratoryId
                             AND student_id = @StudentId
                             AND @IsCorrect = true
                             AND EXISTS (SELECT 1 FROM laboratory_flag_attempts WHERE id = @Id);

                           SELECT
                               EXISTS (SELECT 1 FROM laboratory_flag_attempts WHERE id = @Id) AS "Recorded",
                               COALESCE((
                                   SELECT GREATEST(lw.max_points - COALESCE(SUM(h.penalty_points), 0), 0)::int
                                   FROM laboratory_works lw
                                   LEFT JOIN student_laboratory_hints sh ON sh.laboratory_work_id = lw.id AND sh.student_id = @StudentId
                                   LEFT JOIN laboratory_hints h ON h.id = sh.laboratory_hint_id
                                   WHERE lw.id = @LaboratoryId
                                   GROUP BY lw.max_points
                               ), 0) AS "EarnedPoints";
                           """;

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        using var grid = await connection.QueryMultipleAsync(new CommandDefinition(sql, new
        {
            LockKey = $"laboratory_flag:{studentId:N}:{laboratoryId:N}",
            ProgressId = UUIDNext.Uuid.NewSequential(),
            InProgressStatus = (int)StudentLaboratoryStatus.InProgress,
            CompletedStatus = (int)StudentLaboratoryStatus.Accepted,
            Id = UUIDNext.Uuid.NewSequential(),
            StudentId = studentId,
            LaboratoryId = laboratoryId,
            attempt.SubmittedFlagHash,
            attempt.SubmittedFlagMasked,
            attempt.IsCorrect,
            attempt.ForeignFlagOwnerId,
            CreateDateUtc = window.NowUtc,
            window.SinceUtc,
            Take = window.MaxFailedAttempts
        }, cancellationToken: cancellationToken));

        await grid.ReadAsync();
        var history = await ReadFlagAttemptHistoryAsync(grid);
        var outcome = await grid.ReadSingleAsync<RecordedFlagAttemptRow>();

        var result = new FlagAttemptRecordResult(outcome.Recorded, history, outcome.EarnedPoints);

        return result;
    }

    private static async Task<FlagAttemptHistory> ReadFlagAttemptHistoryAsync(SqlMapper.GridReader grid)
    {
        var isSolved = await grid.ReadSingleAsync<bool>();
        var failures = (await grid.ReadAsync<DateTime>())
            .Select(x => new DateTimeOffset(DateTime.SpecifyKind(x, DateTimeKind.Utc)))
            .ToList();

        var result = new FlagAttemptHistory(isSolved, failures);

        return result;
    }

    private sealed class RecordedFlagAttemptRow
    {
        public bool Recorded { get; init; }

        public int EarnedPoints { get; init; }
    }

    /// <inheritdoc />
    public async Task<UploadLaboratoryReportResponse> UploadReportAsync(
        Guid studentId,
        Guid laboratoryId,
        SavedLaboratoryReportFileDto file,
        CancellationToken cancellationToken)
    {
        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var laboratoryExists = await connection.QuerySingleAsync<bool>(
            new CommandDefinition("""
            SELECT EXISTS (
                SELECT 1 FROM laboratory_works lw
                WHERE lw.id = @LaboratoryId AND lw.is_published = true AND lw.delete_date_utc IS NULL AND lw.archived_at_utc IS NULL
                  AND (NOT lw.restrict_to_groups OR EXISTS (
                      SELECT 1 FROM laboratory_groups lg JOIN user_groups ug ON ug.group_id = lg.group_id
                      WHERE lg.laboratory_work_id = lw.id AND ug.user_id = @StudentId
                  ))
            );
            """,
            new { LaboratoryId = laboratoryId, StudentId = studentId },
            transaction, cancellationToken: cancellationToken));

        if (!laboratoryExists)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryNotFound, "Лабораторная работа не найдена");
        }

        await EnsureProgressStartedAsync(connection, studentId, laboratoryId, transaction, cancellationToken);

        var report = await connection.QueryFirstOrDefaultAsync<ReportStateDbModel>(
            new CommandDefinition("""
            SELECT
                id AS "Id",
                status AS "Status",
                current_version_number AS "CurrentVersionNumber",
                allow_resubmit AS "AllowResubmit"
            FROM laboratory_reports
            WHERE student_id = @StudentId AND laboratory_work_id = @LaboratoryId
            FOR UPDATE;
            """,
            new { StudentId = studentId, LaboratoryId = laboratoryId },
            transaction, cancellationToken: cancellationToken));

        if (report?.Status is LaboratoryReportStatus.Submitted or LaboratoryReportStatus.UnderReview)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryReportPendingReview, "Предыдущая версия отчета ожидает проверки");
        }

        if (report?.Status == LaboratoryReportStatus.Accepted)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryReportAcceptedFinal, "Принятый отчет нельзя отправить повторно");
        }

        if (report is not null && !report.AllowResubmit)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryReportResubmitForbidden, "Повторная отправка отчета запрещена");
        }

        var nowUtc = DateTimeOffset.UtcNow;
        var reportId = report?.Id ?? UUIDNext.Uuid.NewSequential();
        var versionId = UUIDNext.Uuid.NewSequential();
        var versionNumber = (report?.CurrentVersionNumber ?? 0) + 1;

        if (report is null)
        {
            await connection.ExecuteAsync(
                new CommandDefinition("""
                INSERT INTO laboratory_reports (
                    id, student_id, laboratory_work_id, status, current_version_number,
                    points, teacher_comment, allow_resubmit, create_date_utc, update_date_utc
                )
                VALUES (
                    @ReportId, @StudentId, @LaboratoryId, @Status, @VersionNumber,
                    NULL, NULL, false, @NowUtc, NULL
                );
                """,
                new
                {
                    ReportId = reportId,
                    StudentId = studentId,
                    LaboratoryId = laboratoryId,
                    Status = (int)LaboratoryReportStatus.Submitted,
                    VersionNumber = versionNumber,
                    NowUtc = nowUtc
                },
                transaction, cancellationToken: cancellationToken));
        }
        else
        {
            await connection.ExecuteAsync(
                new CommandDefinition("""
                UPDATE laboratory_reports
                SET status = @Status,
                    current_version_number = @VersionNumber,
                    points = NULL,
                    teacher_comment = NULL,
                    allow_resubmit = false,
                    update_date_utc = @NowUtc
                WHERE id = @ReportId;
                """,
                new
                {
                    ReportId = reportId,
                    Status = (int)LaboratoryReportStatus.Submitted,
                    VersionNumber = versionNumber,
                    NowUtc = nowUtc
                },
                transaction, cancellationToken: cancellationToken));
        }

        await connection.ExecuteAsync(
            new CommandDefinition("""
            INSERT INTO laboratory_report_versions (
                id, laboratory_report_id, version_number, storage_path, original_file_name,
                content_type, file_size_bytes, status, points, teacher_comment,
                checked_by_teacher_id, checked_date_utc, allow_resubmit_after_review,
                create_date_utc
            )
            VALUES (
                @VersionId, @ReportId, @VersionNumber, @StoragePath, @OriginalFileName,
                @ContentType, @FileSizeBytes, @Status, NULL, NULL,
                NULL, NULL, NULL, @NowUtc
            );
            """,
            new
            {
                VersionId = versionId,
                ReportId = reportId,
                VersionNumber = versionNumber,
                file.StoragePath,
                file.OriginalFileName,
                file.ContentType,
                file.FileSizeBytes,
                Status = (int)LaboratoryReportStatus.Submitted,
                NowUtc = nowUtc
            },
            transaction, cancellationToken: cancellationToken));

        await transaction.CommitAsync(cancellationToken);

        return new UploadLaboratoryReportResponse
        {
            ReportId = reportId,
            VersionId = versionId,
            VersionNumber = versionNumber,
            Status = LaboratoryReportStatus.Submitted,
            FileName = file.OriginalFileName,
            FileSizeBytes = file.FileSizeBytes,
            CreateDateUtc = nowUtc
        };
    }

    /// <inheritdoc />
    public async Task<GetMyLaboratoryReportResponse?> GetMyReportAsync(
        Guid studentId,
        Guid laboratoryId,
        CancellationToken cancellationToken)
    {
        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);

        return await GetMyReportInternalAsync(connection, studentId, laboratoryId, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<GetMyProgressResponse> GetMyProgressAsync(Guid studentId, CancellationToken cancellationToken)
    {
        var laboratories = await GetStudentLaboratoriesAsync(
            studentId,
            new GetLaboratoryListRequest { Page = 1, PageSize = 100 },
            cancellationToken);

        var items = laboratories.Items
            .Select(x => new MyProgressLaboratoryDto
            {
                LaboratoryId = x.Id,
                Title = x.Title,
                Status = x.Status,
                EarnedPoints = x.EarnedPoints,
                MaxPoints = x.MaxPoints
            })
            .ToList();

        var completed = items.Count(x => x.Status == StudentLaboratoryStatus.Accepted);
        var pending = items.Count(x => x.Status == StudentLaboratoryStatus.PendingReview);
        var rejected = items.Count(x => x.Status == StudentLaboratoryStatus.RevisionRequired);
        var totalPoints = items.Sum(x => x.MaxPoints);
        var earnedPoints = items.Sum(x => x.EarnedPoints);

        return new GetMyProgressResponse
        {
            Summary = $"Выполнено {completed} из {laboratories.TotalCount}, баллов {earnedPoints}",
            TotalLaboratories = laboratories.TotalCount,
            CompletedLaboratories = completed,
            PendingReviewLaboratories = pending,
            RevisionRequiredLaboratories = rejected,
            RejectedLaboratories = rejected,
            TotalPoints = totalPoints,
            EarnedPoints = earnedPoints,
            ProgressPercent = laboratories.TotalCount == 0 ? 0 : completed * 100 / laboratories.TotalCount,
            Laboratories = items
        };
    }

    /// <inheritdoc />
    public async Task<GetMyGradebookResponse?> GetMyGradebookAsync(Guid studentId, CancellationToken cancellationToken)
    {
        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);

        var student = await connection.QueryFirstOrDefaultAsync<GradebookStudentDto>(
            new CommandDefinition("""
            SELECT
                u.id AS "Id",
                u.full_name AS "FullName",
                g.name AS "GroupName"
            FROM users u
            LEFT JOIN user_groups ug ON ug.user_id = u.id
            LEFT JOIN groups g ON g.id = ug.group_id
            WHERE u.id = @StudentId;
            """,
            new { StudentId = studentId }, cancellationToken: cancellationToken));

        if (student is null)
        {
            return null;
        }

        var record = await connection.QueryFirstOrDefaultAsync<GradebookRecordDbModel>(
            new CommandDefinition("""
            SELECT
                COALESCE(attendance_percent, 0) AS "AttendancePercent",
                COALESCE(is_exam_allowed, false) AS "IsExamAllowed",
                COALESCE(has_automatic_grade, false) AS "HasAutomaticGrade"
            FROM student_gradebook_records
            WHERE student_id = @StudentId;
            """,
            new { StudentId = studentId }, cancellationToken: cancellationToken));

        var laboratories = (await connection.QueryAsync<MyGradebookLaboratoryDto>(
            new CommandDefinition("""
            SELECT
                lw.id AS "LaboratoryId",
                lw.title AS "Title",
                CASE
                    WHEN r.status = 4 THEN 3
                    WHEN lp.status = 3 THEN 3
                    WHEN r.id IS NOT NULL OR lp.id IS NOT NULL THEN 1
                    ELSE 0
                END AS "LaboratoryStatus",
                COALESCE(r.status, 0) AS "Status",
                r.points AS "Points",
                lw.max_points AS "MaxPoints",
                r.teacher_comment AS "TeacherComment"
            FROM laboratory_works lw
            LEFT JOIN laboratory_reports r ON r.laboratory_work_id = lw.id AND r.student_id = @StudentId
            LEFT JOIN laboratory_progress lp ON lp.laboratory_work_id = lw.id AND lp.student_id = @StudentId
            WHERE lw.is_published = true AND lw.delete_date_utc IS NULL
              AND (NOT lw.restrict_to_groups OR EXISTS (
                  SELECT 1 FROM laboratory_groups lg
                  JOIN user_groups assigned_ug ON assigned_ug.group_id = lg.group_id
                  WHERE lg.laboratory_work_id = lw.id AND assigned_ug.user_id = @StudentId
              ))
              AND (lw.restrict_to_groups OR lw.created_by_teacher_id IN (
                  SELECT DISTINCT tg.teacher_id
                  FROM user_groups ug
                  JOIN teacher_groups tg ON tg.group_id = ug.group_id
                  WHERE ug.user_id = @StudentId
              ))
            ORDER BY lw.sort_order, lw.title;
            """,
            new { StudentId = studentId }, cancellationToken: cancellationToken))).ToList();

        return new GetMyGradebookResponse
        {
            Student = student,
            AttendancePercent = record?.AttendancePercent ?? 0,
            IsExamAllowed = record?.IsExamAllowed ?? false,
            HasAutomaticGrade = record?.HasAutomaticGrade ?? false,
            TotalPoints = laboratories
                .Where(x => x.Status == LaboratoryReportStatus.Accepted)
                .Sum(x => x.Points ?? 0),
            Laboratories = laboratories
        };
    }

    /// <inheritdoc />
    public async Task<GetGroupLeaderboardResponse> GetGroupLeaderboardAsync(
        Guid studentId,
        CancellationToken cancellationToken)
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
                           -- CB-13: баллы дают только пары «студент — работа» с принятым отчётом или верным флагом,
                           -- остальные пары прежнего CROSS JOIN со всеми работами давали 0. Пары собираются отдельно
                           -- для каждого студента группы (LATERAL с GROUP BY не разворачивается в общий hash join),
                           -- поэтому отчёты и попытки читаются по индексам студента
                           -- (ux_laboratory_reports_student_id_laboratory_work_id,
                           -- ix_laboratory_flag_attempts_correct_student_work), а не целыми таблицами.
                           -- Пара (student_id, laboratory_work_id) у отчёта уникальна, поэтому MAX(points) — балл отчёта
                           student_points AS (
                               SELECT
                                   gs.id AS student_id,
                                   gs.full_name,
                                   COALESCE(earned.points, 0)::int AS earned_points
                               FROM group_students gs
                               CROSS JOIN LATERAL (
                                   SELECT SUM(
                                       GREATEST(
                                           COALESCE(
                                               CASE WHEN sp.accepted AND visible.ok THEN sp.report_points ELSE NULL END,
                                               CASE WHEN sp.solved AND visible.ok
                                                    THEN lw.max_points - penalty.points
                                                    ELSE 0 END
                                           ), 0
                                       )
                                   ) AS points
                                   FROM (
                                       SELECT pair.laboratory_work_id,
                                              BOOL_OR(pair.accepted) AS accepted,
                                              MAX(pair.report_points) AS report_points,
                                              BOOL_OR(pair.solved) AS solved
                                       FROM (
                                           SELECT r.laboratory_work_id, true AS accepted, r.points AS report_points,
                                                  false AS solved
                                           FROM laboratory_reports r
                                           WHERE r.student_id = gs.id AND r.status = 4
                                           UNION ALL
                                           SELECT fa.laboratory_work_id, false, NULL::int, true
                                           FROM laboratory_flag_attempts fa
                                           WHERE fa.student_id = gs.id AND fa.is_correct
                                       ) pair
                                       GROUP BY pair.laboratory_work_id
                                   ) sp
                                   JOIN laboratory_works lw ON lw.id = sp.laboratory_work_id
                                       AND lw.is_published = true AND lw.delete_date_utc IS NULL
                                   CROSS JOIN LATERAL (
                                       SELECT NOT lw.restrict_to_groups OR EXISTS (
                                           SELECT 1 FROM user_groups aug
                                           JOIN laboratory_groups lg ON lg.group_id = aug.group_id
                                           WHERE aug.user_id = gs.id AND lg.laboratory_work_id = lw.id
                                       ) AS ok
                                   ) visible
                                   CROSS JOIN LATERAL (
                                       SELECT COALESCE(SUM(h.penalty_points), 0)::int AS points
                                       FROM student_laboratory_hints sh
                                       JOIN laboratory_hints h ON h.id = sh.laboratory_hint_id
                                       WHERE sh.student_id = gs.id AND sh.laboratory_work_id = sp.laboratory_work_id
                                   ) penalty
                               ) earned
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

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        var items = (await connection.QueryAsync<LeaderboardItemDto>(
            new CommandDefinition(sql, new { StudentId = studentId }, cancellationToken: cancellationToken))).ToList();

        var currentRank = items.FirstOrDefault(x => x.IsCurrentUser)?.Rank ?? 0;

        return new GetGroupLeaderboardResponse
        {
            CurrentUserRank = currentRank,
            Items = items
        };
    }

    /// <inheritdoc />
    public async Task<PagedResultDto<TeacherLaboratoryListItemDto>> GetTeacherLaboratoriesAsync(
        GetTeacherLaboratoryListRequest request,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken)
    {
        // Константные фрагменты (не значения): активные — ix_laboratory_works_active_teacher_order / _active_order,
        // архив — ix_laboratory_works_archived_teacher (CB-21)
        var archived = request.Archived == true;
        var archiveFilter = archived ? "archived_at_utc IS NOT NULL" : "archived_at_utc IS NULL";
        var order = archived ? "archived_at_utc DESC, title, id" : "sort_order, title, id";
        var sql = $"""
                   SELECT COUNT(*)
                   FROM laboratory_works
                   WHERE delete_date_utc IS NULL
                     AND {archiveFilter}
                     AND (@IncludeAll = true OR created_by_teacher_id = @TeacherId)
                     AND (@Block IS NULL OR block = @Block)
                     AND (@Difficulty IS NULL OR difficulty = @Difficulty)
                     AND (@IsPublished IS NULL OR is_published = @IsPublished)
                     AND (@Search IS NULL OR LOWER(title) LIKE LOWER('%' || @Search || '%'));

                   SELECT
                       id AS "Id",
                       title AS "Title",
                       short_description AS "ShortDescription",
                       difficulty AS "Difficulty",
                       block AS "Block",
                       max_points AS "MaxPoints",
                       has_flag AS "HasFlag",
                       flag_mode AS "FlagMode",
                       is_published AS "IsPublished",
                       sort_order AS "SortOrder",
                       deadline_at_utc AS "DeadlineAtUtc",
                       archived_at_utc AS "ArchivedAtUtc",
                       source_laboratory_id AS "SourceLaboratoryId",
                       create_date_utc AS "CreateDateUtc",
                       update_date_utc AS "UpdateDateUtc"
                   FROM laboratory_works
                   WHERE delete_date_utc IS NULL
                     AND {archiveFilter}
                     AND (@IncludeAll = true OR created_by_teacher_id = @TeacherId)
                     AND (@Block IS NULL OR block = @Block)
                     AND (@Difficulty IS NULL OR difficulty = @Difficulty)
                     AND (@IsPublished IS NULL OR is_published = @IsPublished)
                     AND (@Search IS NULL OR LOWER(title) LIKE LOWER('%' || @Search || '%'))
                   ORDER BY {order}
                   OFFSET @Offset LIMIT @PageSize;
                   """;

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        using var grid = await connection.QueryMultipleAsync(new CommandDefinition(sql, new
        {
            request.Block,
            Difficulty = (int?)request.Difficulty,
            request.IsPublished,
            request.Search,
            TeacherId = teacherId,
            IncludeAll = includeAll,
            Offset = (request.Page - 1) * request.PageSize,
            request.PageSize
        }, cancellationToken: cancellationToken));

        var totalCount = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<TeacherLaboratoryListItemDto>()).ToList();

        return new PagedResultDto<TeacherLaboratoryListItemDto>(items, totalCount, request.Page, request.PageSize);
    }

    /// <inheritdoc />
    public async Task<GetTeacherLaboratoryDetailsResponse?> GetTeacherLaboratoryDetailsAsync(
        Guid laboratoryId,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken)
    {
        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);

        var laboratory = await connection.QueryFirstOrDefaultAsync<GetTeacherLaboratoryDetailsResponse>(
            new CommandDefinition("""
            SELECT
                id AS "Id",
                title AS "Title",
                short_description AS "ShortDescription",
                description AS "Description",
                narrative AS "Narrative",
                goal AS "Goal",
                environment_url AS "EnvironmentUrl",
                credentials AS "Credentials",
                difficulty AS "Difficulty",
                block AS "Block",
                max_points AS "MaxPoints",
                has_flag AS "HasFlag",
                CASE WHEN expected_flag_hash IS NULL THEN false ELSE true END AS "HasExpectedFlag",
                flag_mode AS "FlagMode",
                CASE WHEN flag_mode = 1 THEN flag_template END AS "FlagTemplate",
                flag_secret_encrypted IS NOT NULL AS "HasFlagSecret",
                is_published AS "IsPublished",
                restrict_to_groups AS "RestrictToGroups",
                sort_order AS "SortOrder",
                deadline_at_utc AS "DeadlineAtUtc",
                create_date_utc AS "CreateDateUtc",
                update_date_utc AS "UpdateDateUtc",
                delete_date_utc AS "DeleteDateUtc",
                archived_at_utc AS "ArchivedAtUtc",
                source_laboratory_id AS "SourceLaboratoryId",
                (SELECT src.title FROM laboratory_works src WHERE src.id = laboratory_works.source_laboratory_id) AS "SourceLaboratoryTitle"
            FROM laboratory_works
            WHERE id = @LaboratoryId
              AND (@IncludeAll = true OR created_by_teacher_id = @TeacherId)
            LIMIT 1;
            """,
            new { LaboratoryId = laboratoryId, TeacherId = teacherId, IncludeAll = includeAll }, cancellationToken: cancellationToken));

        if (laboratory is null)
        {
            return null;
        }

        var hints = (await connection.QueryAsync<LaboratoryHintInputDto>(
            new CommandDefinition("""
            SELECT
                id AS "Id",
                order_number AS "OrderNumber",
                title AS "Title",
                text AS "Text",
                penalty_points AS "PenaltyPoints"
            FROM laboratory_hints
            WHERE laboratory_work_id = @LaboratoryId
            ORDER BY order_number;
            """,
            new { LaboratoryId = laboratoryId }, cancellationToken: cancellationToken))).ToList();

        var groupIds = (await connection.QueryAsync<Guid>(
            new CommandDefinition("SELECT group_id FROM laboratory_groups WHERE laboratory_work_id = @LaboratoryId ORDER BY group_id;",
            new { LaboratoryId = laboratoryId }, cancellationToken: cancellationToken))).ToArray();
        return laboratory with { Hints = hints, GroupIds = groupIds };
    }

    /// <inheritdoc />
    public Task<string?> GetExpectedFlagHashAsync(Guid laboratoryId, CancellationToken cancellationToken)
    {
        return _connection.QueryFirstOrDefaultAsync<string>(
            """
            SELECT expected_flag_hash
            FROM laboratory_works
            WHERE id = @LaboratoryId;
            """,
            new { LaboratoryId = laboratoryId },
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Guid> CreateLaboratoryAsync(
        Guid laboratoryId,
        CreateLaboratoryRequest request,
        string? expectedFlagHash,
        LaboratoryFlagWrite flag,
        Guid teacherId,
        CancellationToken cancellationToken)
    {
        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var nowUtc = DateTimeOffset.UtcNow;

        await connection.ExecuteAsync(
            new CommandDefinition("""
            INSERT INTO laboratory_works (
                id, title, short_description, description, narrative, goal,
                environment_url, credentials, difficulty, block, max_points,
                has_flag, expected_flag_hash, created_by_teacher_id, is_published, sort_order,
                deadline_at_utc, create_date_utc, update_date_utc, delete_date_utc,
                flag_mode, flag_template, flag_secret_encrypted
            )
            VALUES (
                @Id, @Title, @ShortDescription, @Description, @Narrative, @Goal,
                @EnvironmentUrl, @Credentials, @Difficulty, @Block, @MaxPoints,
                @HasFlag, @ExpectedFlagHash, @TeacherId, @IsPublished, @SortOrder,
                @DeadlineAtUtc, @NowUtc, NULL, NULL,
                @FlagMode, @FlagTemplate, @FlagSecretEncrypted
            );
            """,
            new
            {
                Id = laboratoryId,
                request.Title,
                request.ShortDescription,
                request.Description,
                request.Narrative,
                request.Goal,
                request.EnvironmentUrl,
                request.Credentials,
                Difficulty = (int)request.Difficulty,
                request.Block,
                request.MaxPoints,
                request.HasFlag,
                ExpectedFlagHash = expectedFlagHash,
                TeacherId = teacherId,
                request.IsPublished,
                request.SortOrder,
                DeadlineAtUtc = request.DeadlineAtUtc?.ToUniversalTime(),
                NowUtc = nowUtc,
                FlagMode = (int)flag.Mode,
                FlagTemplate = flag.Template,
                FlagSecretEncrypted = flag.NewSecretProtected
            },
            transaction, cancellationToken: cancellationToken));

        await SaveGroupsAsync(connection, transaction, laboratoryId, request.GroupIds, cancellationToken);
        await InsertHintsAsync(connection, transaction, laboratoryId, request.Hints, nowUtc, cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return laboratoryId;
    }

    /// <inheritdoc />
    public async Task UpdateLaboratoryAsync(
        Guid laboratoryId,
        UpdateLaboratoryRequest request,
        string? expectedFlagHash,
        bool updateFlagHash,
        LaboratoryFlagWrite flag,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken)
    {
        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // Строка блокируется до конца транзакции: архивирование не проскочит между проверкой и записью (CB-21)
        var state = await connection.QueryFirstOrDefaultAsync<bool?>(
            new CommandDefinition("""
            SELECT archived_at_utc IS NOT NULL
            FROM laboratory_works
            WHERE id = @LaboratoryId
              AND delete_date_utc IS NULL
              AND (@IncludeAll = true OR created_by_teacher_id = @TeacherId)
            FOR UPDATE;
            """,
            new { LaboratoryId = laboratoryId, TeacherId = teacherId, IncludeAll = includeAll },
            transaction, cancellationToken: cancellationToken));

        if (state is null)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryNotFound, "Лабораторная работа не найдена");
        }

        if (state == true)
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryArchived,
                "Работа в архиве. Верните её из архива, чтобы изменить");
        }

        var nowUtc = DateTimeOffset.UtcNow;

        await connection.ExecuteAsync(
            new CommandDefinition("""
            UPDATE laboratory_works
            SET title = @Title,
                short_description = @ShortDescription,
                description = @Description,
                narrative = @Narrative,
                goal = @Goal,
                environment_url = @EnvironmentUrl,
                credentials = @Credentials,
                difficulty = @Difficulty,
                block = @Block,
                max_points = @MaxPoints,
                has_flag = @HasFlag,
                expected_flag_hash = CASE
                    WHEN @HasFlag = false THEN NULL
                    WHEN @UpdateFlagHash = true THEN @ExpectedFlagHash
                    ELSE expected_flag_hash
                END,
                flag_mode = @FlagMode,
                flag_template = COALESCE(@FlagTemplate, flag_template),
                flag_secret_encrypted = COALESCE(flag_secret_encrypted, @FlagSecretEncrypted),
                is_published = @IsPublished,
                sort_order = @SortOrder,
                deadline_at_utc = @DeadlineAtUtc,
                update_date_utc = @NowUtc
            WHERE id = @LaboratoryId;
            """,
            new
            {
                LaboratoryId = laboratoryId,
                request.Title,
                request.ShortDescription,
                request.Description,
                request.Narrative,
                request.Goal,
                request.EnvironmentUrl,
                request.Credentials,
                Difficulty = (int)request.Difficulty,
                request.Block,
                request.MaxPoints,
                request.HasFlag,
                ExpectedFlagHash = expectedFlagHash,
                UpdateFlagHash = updateFlagHash,
                FlagMode = (int)flag.Mode,
                FlagTemplate = flag.Template,
                FlagSecretEncrypted = flag.NewSecretProtected,
                request.IsPublished,
                request.SortOrder,
                DeadlineAtUtc = request.DeadlineAtUtc?.ToUniversalTime(),
                NowUtc = nowUtc
            },
            transaction, cancellationToken: cancellationToken));

        if (request.GroupIds is not null)
            await SaveGroupsAsync(connection, transaction, laboratoryId, request.GroupIds, cancellationToken);

        var keptHintIds = request.Hints
            .Where(x => x.Id.HasValue)
            .Select(x => x.Id!.Value)
            .ToArray();

        await connection.ExecuteAsync(
            new CommandDefinition("""
            DELETE FROM laboratory_hints
            WHERE laboratory_work_id = @LaboratoryId
              AND (array_length(@KeptHintIds, 1) IS NULL OR id <> ALL(@KeptHintIds));
            """,
            new { LaboratoryId = laboratoryId, KeptHintIds = keptHintIds },
            transaction, cancellationToken: cancellationToken));

        foreach (var hint in request.Hints)
        {
            if (hint.Id.HasValue)
            {
                await connection.ExecuteAsync(
                    new CommandDefinition("""
                    UPDATE laboratory_hints
                    SET order_number = @OrderNumber,
                        title = @Title,
                        text = @Text,
                        penalty_points = @PenaltyPoints,
                        update_date_utc = @NowUtc
                    WHERE id = @Id AND laboratory_work_id = @LaboratoryId;
                    """,
                    new
                    {
                        hint.Id,
                        LaboratoryId = laboratoryId,
                        hint.OrderNumber,
                        hint.Title,
                        hint.Text,
                        hint.PenaltyPoints,
                        NowUtc = nowUtc
                    },
                    transaction, cancellationToken: cancellationToken));

                continue;
            }

            await InsertHintAsync(connection, transaction, laboratoryId, hint, nowUtc, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private const string FlagSettingsColumns = """
        SELECT
            has_flag AS "HasFlag",
            flag_mode AS "Mode",
            flag_template AS "Template",
            flag_secret_encrypted AS "SecretProtected",
            expected_flag_hash IS NOT NULL AS "HasExpectedFlag"
        FROM laboratory_works
        """;

    /// <summary>
    /// Попытка сдать чужой флаг с именами студента и владельца флага (группа — первая по имени)
    /// </summary>
    private const string ForeignFlagAttemptColumns = """
        SELECT
            fa.id AS "AttemptId",
            fa.student_id AS "StudentId",
            s.full_name AS "StudentFullName",
            (SELECT g.name FROM user_groups ug JOIN groups g ON g.id = ug.group_id
             WHERE ug.user_id = fa.student_id ORDER BY g.name LIMIT 1) AS "StudentGroupName",
            fa.foreign_flag_owner_id AS "OwnerId",
            o.full_name AS "OwnerFullName",
            fa.create_date_utc AS "AttemptedAtUtc"
        FROM laboratory_flag_attempts fa
        JOIN users s ON s.id = fa.student_id
        LEFT JOIN users o ON o.id = fa.foreign_flag_owner_id
        """;

    /// <inheritdoc />
    public async Task<LaboratoryFlagSettings?> GetFlagSettingsAsync(Guid laboratoryId, CancellationToken cancellationToken)
    {
        var row = await _connection.QueryFirstOrDefaultAsync<FlagSettingsRow>(
            $"{FlagSettingsColumns} WHERE id = @LaboratoryId;",
            new { LaboratoryId = laboratoryId },
            cancellationToken);

        return row?.ToSettings();
    }

    /// <inheritdoc />
    public async Task<LaboratoryFlagSettings?> GetTeacherFlagSettingsAsync(
        Guid laboratoryId,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken)
    {
        var row = await _connection.QueryFirstOrDefaultAsync<FlagSettingsRow>(
            $"""
             {FlagSettingsColumns}
             WHERE id = @LaboratoryId
               AND delete_date_utc IS NULL
               AND (@IncludeAll = true OR created_by_teacher_id = @TeacherId);
             """,
            new { LaboratoryId = laboratoryId, TeacherId = teacherId, IncludeAll = includeAll },
            cancellationToken);

        return row?.ToSettings();
    }

    /// <inheritdoc />
    public async Task<bool> ReplaceFlagSecretAsync(
        Guid laboratoryId,
        Guid teacherId,
        bool includeAll,
        string secretProtected,
        CancellationToken cancellationToken)
    {
        var affected = await _connection.ExecuteAsync(
            """
            UPDATE laboratory_works
            SET flag_secret_encrypted = @SecretProtected,
                update_date_utc = @NowUtc
            WHERE id = @LaboratoryId
              AND delete_date_utc IS NULL
              AND flag_mode = 1
              AND (@IncludeAll = true OR created_by_teacher_id = @TeacherId);
            """,
            new
            {
                LaboratoryId = laboratoryId,
                TeacherId = teacherId,
                IncludeAll = includeAll,
                SecretProtected = secretProtected,
                NowUtc = DateTimeOffset.UtcNow
            },
            cancellationToken);

        return affected > 0;
    }

    /// <inheritdoc />
    public Task<IReadOnlyCollection<Guid>> GetFlagCandidateStudentIdsAsync(
        Guid laboratoryId,
        Guid excludeStudentId,
        CancellationToken cancellationToken)
    {
        // Владелец флага видел свой ключ стенда только на странице работы, а она создаёт laboratory_progress —
        // поэтому открывшие работу покрывают всех возможных владельцев. Участники групп, которым работа доступна,
        // добавлены как в списке работ студента: закреплённые группы или группы автора.
        // Индексы: уникальный (laboratory_work_id, student_id) у laboratory_progress, laboratory_groups по работе,
        // user_groups по группе, teacher_groups по преподавателю
        return _connection.QueryAsync<Guid>(
            """
            SELECT lp.student_id
            FROM laboratory_progress lp
            WHERE lp.laboratory_work_id = @LaboratoryId AND lp.student_id <> @ExcludeStudentId
            UNION
            SELECT ug.user_id
            FROM laboratory_works lw
            JOIN user_groups ug ON (
                (lw.restrict_to_groups AND EXISTS (
                    SELECT 1 FROM laboratory_groups lg
                    WHERE lg.laboratory_work_id = lw.id AND lg.group_id = ug.group_id))
                OR (NOT lw.restrict_to_groups AND EXISTS (
                    SELECT 1 FROM teacher_groups tg
                    WHERE tg.teacher_id = lw.created_by_teacher_id AND tg.group_id = ug.group_id))
            )
            JOIN users u ON u.id = ug.user_id AND u.role = @StudentRole
            WHERE lw.id = @LaboratoryId AND ug.user_id <> @ExcludeStudentId;
            """,
            new
            {
                LaboratoryId = laboratoryId,
                ExcludeStudentId = excludeStudentId,
                StudentRole = (int)UserRole.Student
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<ForeignFlagNotificationContext?> GetForeignFlagNotificationContextAsync(
        Guid laboratoryId,
        Guid studentId,
        Guid ownerId,
        CancellationToken cancellationToken)
    {
        return _connection.QueryFirstOrDefaultAsync<ForeignFlagNotificationContext>(
            """
            SELECT
                lw.created_by_teacher_id AS "TeacherId",
                lw.title AS "LaboratoryTitle",
                COALESCE(s.full_name, '') AS "StudentFullName",
                COALESCE(o.full_name, '') AS "OwnerFullName"
            FROM laboratory_works lw
            LEFT JOIN users s ON s.id = @StudentId
            LEFT JOIN users o ON o.id = @OwnerId
            WHERE lw.id = @LaboratoryId;
            """,
            new { LaboratoryId = laboratoryId, StudentId = studentId, OwnerId = ownerId },
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<PagedResultDto<ForeignFlagAttemptDto>?> GetForeignFlagAttemptsAsync(
        Guid laboratoryId,
        Guid teacherId,
        bool includeAll,
        GetForeignFlagAttemptsRequest request,
        CancellationToken cancellationToken)
    {
        // Индекс ix_laboratory_flag_attempts_foreign_work_date: и счётчик, и страница идут по частичному индексу
        var sql = $"""
                   SELECT EXISTS (
                       SELECT 1 FROM laboratory_works
                       WHERE id = @LaboratoryId AND (@IncludeAll = true OR created_by_teacher_id = @TeacherId)
                   );

                   SELECT COUNT(*)::int
                   FROM laboratory_flag_attempts
                   WHERE laboratory_work_id = @LaboratoryId AND foreign_flag_owner_id IS NOT NULL;

                   {ForeignFlagAttemptColumns}
                   WHERE fa.laboratory_work_id = @LaboratoryId AND fa.foreign_flag_owner_id IS NOT NULL
                   ORDER BY fa.create_date_utc DESC, fa.id DESC
                   OFFSET @Offset LIMIT @PageSize;
                   """;

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        using var grid = await connection.QueryMultipleAsync(new CommandDefinition(sql, new
        {
            LaboratoryId = laboratoryId,
            TeacherId = teacherId,
            IncludeAll = includeAll,
            Offset = (request.Page - 1) * request.PageSize,
            request.PageSize
        }, cancellationToken: cancellationToken));

        var owned = await grid.ReadSingleAsync<bool>();
        var total = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<ForeignFlagAttemptDto>()).ToList();

        if (!owned)
        {
            return null;
        }

        return new PagedResultDto<ForeignFlagAttemptDto>(items, total, request.Page, request.PageSize);
    }

    private sealed class FlagSettingsRow
    {
        public bool HasFlag { get; init; }
        public int Mode { get; init; }
        public string? Template { get; init; }
        public string? SecretProtected { get; init; }
        public bool HasExpectedFlag { get; init; }

        public LaboratoryFlagSettings ToSettings() =>
            new(HasFlag, (LaboratoryFlagMode)Mode, Template, SecretProtected, HasExpectedFlag);
    }

    /// <summary>
    /// Отчёты, которые видит преподаватель (автор работы и ведёт группу студента; admin — все), с фильтрами списка.
    /// Обслуживается ux_laboratory_reports_student_id_laboratory_work_id / ix_laboratory_reports_work_status
    /// и ux_laboratory_report_versions_report_id_version_number
    /// </summary>
    private const string TeacherReportsFrom = """
        FROM laboratory_reports r
        JOIN laboratory_works lw ON lw.id = r.laboratory_work_id
        JOIN users u ON u.id = r.student_id
        LEFT JOIN user_groups ug ON ug.user_id = u.id
        LEFT JOIN groups g ON g.id = ug.group_id
        """;

    /// <summary>Последняя версия отчёта — для даты сдачи; в подсчёт строк списка не входит (план счётчика прежний)</summary>
    private const string TeacherReportsCurrentVersion = """
        JOIN laboratory_report_versions rv ON rv.laboratory_report_id = r.id AND rv.version_number = r.current_version_number
        """;

    private const string TeacherReportsWhere = """
        WHERE (
                @IncludeAll = true
                OR (
                    lw.created_by_teacher_id = @TeacherId
                    AND EXISTS (
                        SELECT 1
                        FROM teacher_groups tg
                        JOIN user_groups sug ON sug.group_id = tg.group_id
                        WHERE tg.teacher_id = @TeacherId
                          AND sug.user_id = r.student_id
                    )
                )
            )
          AND (@LaboratoryId IS NULL OR lw.id = @LaboratoryId)
          AND (@Search IS NULL
               OR LOWER(u.full_name) LIKE LOWER('%' || @Search || '%')
               OR LOWER(lw.title) LIKE LOWER('%' || @Search || '%'))
          AND (@GroupName IS NULL OR g.name = @GroupName)
        """;

    /// <summary>Порог «ждёт дольше N дней» для сводки очереди</summary>
    internal const int ReviewLongWaitDays = 5;

    /// <inheritdoc />
    public async Task<PagedResultDto<TeacherReportListItemDto>> GetTeacherReportsAsync(
        GetTeacherReportListRequest request,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken)
    {
        const string statusFilter = """
              AND (@Status IS NULL OR r.status = @Status)
              AND (@Pending = false OR r.status IN (1, 2))
            """;

        // Порядок выбирается параметром (а не склейкой): очередь проверки — от старых к новым
        const string sql = $"""
                           SELECT COUNT(*)
                           {TeacherReportsFrom}
                           {TeacherReportsWhere}
                           {statusFilter};

                           SELECT
                               r.id AS "ReportId",
                               lw.id AS "LaboratoryId",
                               lw.title AS "LaboratoryTitle",
                               u.id AS "StudentId",
                               u.full_name AS "StudentFullName",
                               g.name AS "GroupName",
                               r.current_version_number AS "CurrentVersionNumber",
                               r.status AS "Status",
                               r.points AS "Points",
                               lw.max_points AS "MaxPoints",
                               r.allow_resubmit AS "AllowResubmit",
                               r.create_date_utc AS "CreateDateUtc",
                               r.update_date_utc AS "UpdateDateUtc",
                               rv.create_date_utc AS "LastSubmitDateUtc"
                           {TeacherReportsFrom}
                           {TeacherReportsCurrentVersion}
                           {TeacherReportsWhere}
                           {statusFilter}
                           ORDER BY
                               CASE WHEN @Oldest THEN rv.create_date_utc END ASC,
                               CASE WHEN NOT @Oldest THEN rv.create_date_utc END DESC,
                               r.id
                           OFFSET @Offset LIMIT @PageSize;
                           """;

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        using var grid = await connection.QueryMultipleAsync(new CommandDefinition(sql, new
        {
            Status = (int?)request.Status,
            request.Pending,
            request.LaboratoryId,
            Search = string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim(),
            request.GroupName,
            TeacherId = teacherId,
            IncludeAll = includeAll,
            Oldest = request.Sort == TeacherReportSort.Oldest,
            Offset = (request.Page - 1) * request.PageSize,
            request.PageSize
        }, cancellationToken: cancellationToken));

        var totalCount = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<TeacherReportListItemDto>()).ToList();

        return new PagedResultDto<TeacherReportListItemDto>(items, totalCount, request.Page, request.PageSize);
    }

    /// <inheritdoc />
    public async Task<TeacherReportSummaryDto> GetTeacherReportSummaryAsync(
        GetTeacherReportSummaryRequest request,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken)
    {
        // Одним проходом по тем же строкам, что и список: счётчики вкладок и самая старая ждущая работа
        const string sql = $"""
            SELECT
                COUNT(*) FILTER (WHERE r.status IN (1, 2))::int AS "Pending",
                COUNT(*) FILTER (WHERE r.status IN (1, 2) AND rv.create_date_utc < now() - make_interval(days => @LongWaitDays))::int AS "PendingLong",
                COUNT(*) FILTER (WHERE r.status = 3)::int AS "Revision",
                COUNT(*) FILTER (WHERE r.status = 4)::int AS "Accepted",
                COUNT(*)::int AS "Total",
                MIN(rv.create_date_utc) FILTER (WHERE r.status IN (1, 2)) AS "OldestPendingAtUtc"
            {TeacherReportsFrom}
            {TeacherReportsCurrentVersion}
            {TeacherReportsWhere};
            """;

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        var summary = await connection.QuerySingleAsync<TeacherReportSummaryDto>(new CommandDefinition(sql, new
        {
            request.LaboratoryId,
            Search = string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim(),
            request.GroupName,
            TeacherId = teacherId,
            IncludeAll = includeAll,
            LongWaitDays = ReviewLongWaitDays
        }, cancellationToken: cancellationToken));

        return summary with { LongWaitDays = ReviewLongWaitDays };
    }

    /// <inheritdoc />
    public async Task<GetTeacherReportDetailsResponse?> GetTeacherReportDetailsAsync(
        Guid reportId,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken)
    {
        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);

        var report = await connection.QueryFirstOrDefaultAsync<GetTeacherReportDetailsResponse>(
            new CommandDefinition("""
            SELECT
                r.id AS "ReportId",
                r.status AS "Status",
                r.points AS "Points",
                r.teacher_comment AS "TeacherComment",
                r.allow_resubmit AS "AllowResubmit"
            FROM laboratory_reports r
            JOIN laboratory_works lw ON lw.id = r.laboratory_work_id
            WHERE r.id = @ReportId
              AND (
                  @IncludeAll = true
                  OR (
                      -- Как в списке отчётов: работа преподавателя и студент из его группы
                      lw.created_by_teacher_id = @TeacherId
                      AND EXISTS (
                          SELECT 1
                          FROM teacher_groups tg
                          JOIN user_groups sug ON sug.group_id = tg.group_id
                          WHERE tg.teacher_id = @TeacherId
                            AND sug.user_id = r.student_id
                      )
                  )
              );
            """,
            new { ReportId = reportId, TeacherId = teacherId, IncludeAll = includeAll }, cancellationToken: cancellationToken));

        if (report is null)
        {
            return null;
        }

        var laboratory = await connection.QuerySingleAsync<TeacherReportLaboratoryDto>(
            new CommandDefinition("""
            SELECT
                lw.id AS "Id",
                lw.title AS "Title",
                lw.max_points AS "MaxPoints"
            FROM laboratory_reports r
            JOIN laboratory_works lw ON lw.id = r.laboratory_work_id
            WHERE r.id = @ReportId;
            """,
            new { ReportId = reportId }, cancellationToken: cancellationToken));

        var student = await connection.QuerySingleAsync<GradebookStudentDto>(
            new CommandDefinition("""
            SELECT
                u.id AS "Id",
                u.full_name AS "FullName",
                g.name AS "GroupName"
            FROM laboratory_reports r
            JOIN users u ON u.id = r.student_id
            LEFT JOIN user_groups ug ON ug.user_id = u.id
            LEFT JOIN groups g ON g.id = ug.group_id
            WHERE r.id = @ReportId;
            """,
            new { ReportId = reportId }, cancellationToken: cancellationToken));

        var versions = (await connection.QueryAsync<LaboratoryReportVersionDto>(
            new CommandDefinition("""
            SELECT
                rv.id AS "VersionId",
                rv.version_number AS "VersionNumber",
                rv.original_file_name AS "OriginalFileName",
                rv.file_size_bytes AS "FileSizeBytes",
                rv.content_type AS "ContentType",
                rv.status AS "Status",
                rv.points AS "Points",
                rv.teacher_comment AS "TeacherComment",
                rv.create_date_utc AS "CreateDateUtc",
                rv.checked_by_teacher_id AS "CheckedByTeacherId",
                t.full_name AS "CheckedByTeacherFullName",
                rv.checked_date_utc AS "CheckedDateUtc",
                '/public/api/v1/teacher/reports/' || @ReportId || '/versions/' || rv.id || '/file' AS "FileDownloadUrl"
            FROM laboratory_report_versions rv
            LEFT JOIN users t ON t.id = rv.checked_by_teacher_id
            WHERE rv.laboratory_report_id = @ReportId
            ORDER BY rv.version_number DESC;
            """,
            new { ReportId = reportId }, cancellationToken: cancellationToken))).ToList();

        // Индекс ix_laboratory_flag_attempts_foreign_student_work_date
        var foreignFlagAttempts = (await connection.QueryAsync<ForeignFlagAttemptDto>(
            new CommandDefinition($"""
            {ForeignFlagAttemptColumns}
            WHERE fa.student_id = @StudentId
              AND fa.laboratory_work_id = @LaboratoryId
              AND fa.foreign_flag_owner_id IS NOT NULL
            ORDER BY fa.create_date_utc DESC
            LIMIT 20;
            """,
            new { StudentId = student.Id, LaboratoryId = laboratory.Id }, cancellationToken: cancellationToken))).ToList();

        return report with
        {
            Laboratory = laboratory,
            Student = student,
            Versions = versions,
            ForeignFlagAttempts = foreignFlagAttempts
        };
    }

    /// <inheritdoc />
    public Task<LaboratoryReportFileDto?> GetReportFileAsync(
        Guid reportId,
        Guid versionId,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken)
    {
        return _connection.QueryFirstOrDefaultAsync<LaboratoryReportFileDto>(
            """
            SELECT
                rv.storage_path AS "StoragePath",
                rv.original_file_name AS "OriginalFileName",
                rv.content_type AS "ContentType",
                rv.file_size_bytes AS "FileSizeBytes"
            FROM laboratory_report_versions rv
            JOIN laboratory_reports r ON r.id = rv.laboratory_report_id
            JOIN laboratory_works lw ON lw.id = r.laboratory_work_id
            WHERE rv.id = @VersionId
              AND rv.laboratory_report_id = @ReportId
              AND (
                  @IncludeAll = true
                  OR (
                      -- Как в списке отчётов: работа преподавателя и студент из его группы
                      lw.created_by_teacher_id = @TeacherId
                      AND EXISTS (
                          SELECT 1
                          FROM teacher_groups tg
                          JOIN user_groups sug ON sug.group_id = tg.group_id
                          WHERE tg.teacher_id = @TeacherId
                            AND sug.user_id = r.student_id
                      )
                  )
              );
            """,
            new { ReportId = reportId, VersionId = versionId, TeacherId = teacherId, IncludeAll = includeAll },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<LaboratoryReportFileDto?> GetStudentReportFileAsync(
        Guid studentId,
        Guid laboratoryId,
        Guid versionId,
        CancellationToken cancellationToken)
    {
        return _connection.QueryFirstOrDefaultAsync<LaboratoryReportFileDto>(
            """
            SELECT
                rv.storage_path AS "StoragePath",
                rv.original_file_name AS "OriginalFileName",
                rv.content_type AS "ContentType",
                rv.file_size_bytes AS "FileSizeBytes"
            FROM laboratory_report_versions rv
            JOIN laboratory_reports r ON r.id = rv.laboratory_report_id
            WHERE rv.id = @VersionId
              AND r.student_id = @StudentId
              AND r.laboratory_work_id = @LaboratoryId;
            """,
            new { VersionId = versionId, StudentId = studentId, LaboratoryId = laboratoryId },
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ReviewLaboratoryReportResponse> ReviewReportAsync(
        Guid teacherId,
        bool includeAll,
        Guid reportId,
        ReviewLaboratoryReportRequest request,
        CancellationToken cancellationToken)
    {
        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var report = await connection.QueryFirstOrDefaultAsync<ReviewReportDbModel>(
            new CommandDefinition("""
            SELECT
                r.id AS "ReportId",
                r.student_id AS "StudentId",
                r.laboratory_work_id AS "LaboratoryId",
                r.current_version_number AS "CurrentVersionNumber",
                r.status AS "Status",
                lw.max_points AS "MaxPoints",
                lw.title AS "LaboratoryWorkTitle"
            FROM laboratory_reports r
            JOIN laboratory_works lw ON lw.id = r.laboratory_work_id
            WHERE r.id = @ReportId
              AND (
                  @IncludeAll = true
                  OR (
                      -- Как в списке отчётов: работа преподавателя и студент из его группы
                      lw.created_by_teacher_id = @TeacherId
                      AND EXISTS (
                          SELECT 1
                          FROM teacher_groups tg
                          JOIN user_groups sug ON sug.group_id = tg.group_id
                          WHERE tg.teacher_id = @TeacherId
                            AND sug.user_id = r.student_id
                      )
                  )
              )
            FOR UPDATE;
            """,
            new { ReportId = reportId, TeacherId = teacherId, IncludeAll = includeAll },
            transaction, cancellationToken: cancellationToken));

        if (report is null)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryReportNotFound, "Отчет не найден");
        }

        if (request.Points > report.MaxPoints)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryReviewPointsOutOfRange, "Баллы не могут быть больше максимального балла");
        }

        if (report.Status is not LaboratoryReportStatus.Submitted and not LaboratoryReportStatus.UnderReview)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryReportNotPendingReview, "Проверить можно только отчет в статусе ожидания проверки");
        }

        var version = await connection.QueryFirstOrDefaultAsync<Guid?>(
            new CommandDefinition("""
            SELECT id
            FROM laboratory_report_versions
            WHERE laboratory_report_id = @ReportId AND version_number = @VersionNumber
            FOR UPDATE;
            """,
            new { ReportId = reportId, VersionNumber = report.CurrentVersionNumber },
            transaction, cancellationToken: cancellationToken));

        if (!version.HasValue)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryReportVersionNotFound, "Версия отчета не найдена");
        }

        var nowUtc = DateTimeOffset.UtcNow;
        var points = request.Status == LaboratoryReportStatus.UnderReview ? null : request.Points;
        var allowResubmit = request.Status == LaboratoryReportStatus.Accepted ? false : request.AllowResubmit;

        await connection.ExecuteAsync(
            new CommandDefinition("""
            UPDATE laboratory_report_versions
            SET status = @Status,
                points = @Points,
                teacher_comment = @Comment,
                checked_by_teacher_id = @TeacherId,
                checked_date_utc = @NowUtc,
                allow_resubmit_after_review = @AllowResubmit
            WHERE id = @VersionId;

            UPDATE laboratory_reports
            SET status = @Status,
                points = @Points,
                teacher_comment = @Comment,
                allow_resubmit = @AllowResubmit,
                update_date_utc = @NowUtc
            WHERE id = @ReportId;
            """,
            new
            {
                VersionId = version.Value,
                ReportId = reportId,
                Status = (int)request.Status,
                Points = points,
                Comment = request.Comment,
                TeacherId = teacherId,
                NowUtc = nowUtc,
                AllowResubmit = allowResubmit
            },
            transaction, cancellationToken: cancellationToken));

        await connection.ExecuteAsync(
            new CommandDefinition("""
            INSERT INTO laboratory_progress (
                id, laboratory_work_id, student_id, status, started_at_utc, completed_at_utc
            )
            VALUES (
                @Id, @LaboratoryId, @StudentId, @Status, @StartedAtUtc, @CompletedAtUtc
            )
            ON CONFLICT (laboratory_work_id, student_id) DO UPDATE
            SET status = EXCLUDED.status,
                completed_at_utc = EXCLUDED.completed_at_utc;
            """,
            new
            {
                Id = UUIDNext.Uuid.NewSequential(),
                report.LaboratoryId,
                report.StudentId,
                Status = request.Status == LaboratoryReportStatus.Accepted
                    ? (int)StudentLaboratoryStatus.Accepted
                    : (int)StudentLaboratoryStatus.InProgress,
                StartedAtUtc = nowUtc,
                CompletedAtUtc = request.Status == LaboratoryReportStatus.Accepted ? nowUtc : (DateTimeOffset?)null
            },
            transaction, cancellationToken: cancellationToken));

        await transaction.CommitAsync(cancellationToken);

        return new ReviewLaboratoryReportResponse
        {
            ReportId = reportId,
            StudentId = report.StudentId,
            Status = request.Status,
            Points = points,
            TeacherComment = request.Comment,
            AllowResubmit = allowResubmit,
            CheckedDateUtc = nowUtc,
            LaboratoryTitle = report.LaboratoryWorkTitle
        };
    }

    /// <inheritdoc />
    public Task<PagedResultDto<TeacherGradebookItemDto>> GetTeacherGradebookAsync(
        GetTeacherGradebookRequest request,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken)
        => QueryTeacherGradebookAsync(request, studentId: null, teacherId, includeAll, cancellationToken);

    /// <summary>Фильтры ведомости: один студент, группа, допуск и поиск</summary>
    private const string TeacherGradebookStudentFilters = """
          AND (@StudentId IS NULL OR u.id = @StudentId)
          AND (@GroupName IS NULL OR g.name = @GroupName)
          AND (@IsExamAllowed IS NULL OR COALESCE(sgr.is_exam_allowed, false) = @IsExamAllowed)
          AND (@Search IS NULL OR LOWER(u.full_name) LIKE LOWER('%' || @Search || '%'))
        """;

    /// <summary>Администратор: все студенты с записью ведомости, в том числе без группы</summary>
    private const string TeacherGradebookAllStudents = $"""
        SELECT u.id, u.full_name, g.name AS group_name, sgr.attendance_percent,
               sgr.lessons_attended, sgr.total_lessons, sgr.is_exam_allowed, sgr.has_automatic_grade
        FROM users u
        LEFT JOIN user_groups ug ON ug.user_id = u.id
        LEFT JOIN groups g ON g.id = ug.group_id
        LEFT JOIN student_gradebook_records sgr ON sgr.student_id = u.id
        WHERE u.role = @StudentRole
        {TeacherGradebookStudentFilters}
        """;

    /// <summary>
    /// Преподаватель (CB-13): от своих групп (PK teacher_groups (teacher_id, group_id)) к их студентам
    /// (ix_user_groups_group_id_user_id), а не проверка EXISTS по каждому студенту всей таблицы users.
    /// Пара (teacher_id, group_id) уникальна, поэтому членство не размножается
    /// </summary>
    private const string TeacherGradebookTeacherStudents = $"""
        SELECT u.id, u.full_name, g.name AS group_name, sgr.attendance_percent,
               sgr.lessons_attended, sgr.total_lessons, sgr.is_exam_allowed, sgr.has_automatic_grade
        FROM teacher_groups tg
        JOIN user_groups ug ON ug.group_id = tg.group_id
        JOIN users u ON u.id = ug.user_id
        LEFT JOIN groups g ON g.id = ug.group_id
        LEFT JOIN student_gradebook_records sgr ON sgr.student_id = u.id
        WHERE tg.teacher_id = @TeacherId AND u.role = @StudentRole
        {TeacherGradebookStudentFilters}
        """;

    /// <summary>Баллы за принятые отчёты и число принятых из доступных студенту работ преподавателя</summary>
    private const string TeacherGradebookTotals = """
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
        """;

    /// <summary>
    /// Ведомость преподавателя; <paramref name="studentId"/> сужает выборку до одного студента
    /// (строка после обновления читается по студенту, а не поиском по первой странице).
    /// </summary>
    private async Task<PagedResultDto<TeacherGradebookItemDto>> QueryTeacherGradebookAsync(
        GetTeacherGradebookRequest request,
        Guid? studentId,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken)
    {
        const string pageTail = $"""
            page AS (
                -- Пара (user_id, group_id) уникальна (ux_user_groups_user_id_group_id): одна строка на членство,
                -- баллы больше не умножаются на число одинаковых строк user_groups.
                -- Общее число строк — оконным COUNT до OFFSET/LIMIT (один проход фильтра вместо двух)
                SELECT eligible.*, COUNT(*) OVER () AS total_count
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
                totals.available AS "TotalLaboratories",
                p.total_count AS "TotalCount"
            FROM page p
            {TeacherGradebookTotals}
            ORDER BY p.group_name, p.full_name, p.id;
            """;

        const string adminSql = $"WITH eligible AS ({TeacherGradebookAllStudents}),\n{pageTail}";
        const string teacherSql = $"WITH eligible AS ({TeacherGradebookTeacherStudents}),\n{pageTail}";

        var parameters = new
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
        };

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        var rows = (await connection.QueryAsync<TeacherGradebookItemDto, long, (TeacherGradebookItemDto Item, long Total)>(
            new CommandDefinition(includeAll ? adminSql : teacherSql, parameters, cancellationToken: cancellationToken),
            (item, total) => (item, total),
            splitOn: "TotalCount")).ToList();

        var totalCount = rows.Count > 0 ? (int)rows[0].Total : 0;
        if (rows.Count == 0 && parameters.Offset > 0)
        {
            // Страница за концом списка: общее число прежнее, отдельный счёт только в этом редком случае
            totalCount = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                includeAll ? $"SELECT COUNT(*) FROM ({TeacherGradebookAllStudents}) eligible" : $"SELECT COUNT(*) FROM ({TeacherGradebookTeacherStudents}) eligible",
                parameters, cancellationToken: cancellationToken));
        }

        return new PagedResultDto<TeacherGradebookItemDto>(rows.Select(x => x.Item).ToList(), totalCount, request.Page, request.PageSize);
    }

    /// <summary>Сколько работ помещается столбцами в матрицу ведомости</summary>
    internal const int GradebookMatrixMaxColumns = 60;

    /// <inheritdoc />
    public async Task<TeacherGradebookMatrixResponse> GetTeacherGradebookMatrixAsync(
        GetTeacherGradebookMatrixRequest request,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken)
    {
        // Столбцы — опубликованные неархивные работы преподавателя (admin — все), назначенные выбранной группе
        // или открытые всем; на одну больше лимита, чтобы честно сказать об обрезке
        const string laboratories = """
            SELECT lw.id, lw.title, lw.max_points, lw.sort_order
            FROM laboratory_works lw
            WHERE lw.is_published = true AND lw.delete_date_utc IS NULL AND lw.archived_at_utc IS NULL
              AND (@IncludeAll = true OR lw.created_by_teacher_id = @TeacherId)
              AND (@GroupName IS NULL OR NOT lw.restrict_to_groups OR EXISTS (
                  SELECT 1 FROM laboratory_groups lg
                  JOIN groups lgg ON lgg.id = lg.group_id
                  WHERE lg.laboratory_work_id = lw.id AND lgg.name = @GroupName
              ))
            ORDER BY lw.sort_order, lw.title, lw.id
            LIMIT @ColumnsLimit
            """;

        const string page = """
            SELECT eligible.* FROM eligible
            ORDER BY group_name, full_name, id
            OFFSET @Offset LIMIT @PageSize
            """;

        // Один пакет: число студентов, страница студентов с итогами, столбцы и разреженные ячейки страницы.
        // Ячейки: ux_laboratory_reports_student_id_laboratory_work_id и ix_laboratory_flag_attempts_correct_student_work.
        // Студенты преподавателя — от его групп (CB-13), администратора — все; подставляется константный фрагмент
        var eligibleStudents = includeAll ? TeacherGradebookAllStudents : TeacherGradebookTeacherStudents;
        var sql = $"""
            SELECT COUNT(*) FROM ({eligibleStudents}) eligible;

            WITH eligible AS ({eligibleStudents}),
            page AS ({page})
            SELECT
                p.id AS "StudentId",
                p.full_name AS "FullName",
                p.group_name AS "GroupName",
                COALESCE(p.attendance_percent, 0) AS "AttendancePercent",
                COALESCE(p.lessons_attended, 0) AS "LessonsAttended",
                COALESCE(p.total_lessons, 0) AS "TotalLessons",
                COALESCE(p.is_exam_allowed, false) AS "IsExamAllowed",
                COALESCE(p.has_automatic_grade, false) AS "HasAutomaticGrade",
                COALESCE(totals.points, 0)::int AS "TotalPoints"
            FROM page p
            {TeacherGradebookTotals}
            ORDER BY p.group_name, p.full_name, p.id;

            SELECT id AS "LaboratoryId", title AS "Title", max_points AS "MaxPoints"
            FROM ({laboratories}) labs
            ORDER BY sort_order, title, id;

            WITH eligible AS ({eligibleStudents}),
            page AS ({page}),
            labs AS ({laboratories})
            SELECT cell.*
            FROM (
                SELECT
                    p.id AS "StudentId",
                    l.id AS "LaboratoryId",
                    r.id AS "ReportId",
                    COALESCE(r.status, 0) AS "Status",
                    r.points AS "Points",
                    EXISTS (
                        SELECT 1 FROM laboratory_flag_attempts fa
                        WHERE fa.student_id = p.id AND fa.laboratory_work_id = l.id AND fa.is_correct
                    ) AS "FlagSubmitted"
                FROM page p
                CROSS JOIN labs l
                LEFT JOIN laboratory_reports r ON r.student_id = p.id AND r.laboratory_work_id = l.id
            ) cell
            WHERE cell."ReportId" IS NOT NULL OR cell."FlagSubmitted";
            """;

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        using var grid = await connection.QueryMultipleAsync(new CommandDefinition(sql, new
        {
            StudentRole = (int)UserRole.Student,
            StudentId = (Guid?)null,
            request.GroupName,
            IsExamAllowed = (bool?)null,
            Search = string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim(),
            TeacherId = teacherId,
            IncludeAll = includeAll,
            ColumnsLimit = GradebookMatrixMaxColumns + 1,
            Offset = (request.Page - 1) * request.PageSize,
            request.PageSize
        }, cancellationToken: cancellationToken));

        var totalCount = await grid.ReadSingleAsync<int>();
        var students = (await grid.ReadAsync<GradebookMatrixRowDto>()).ToList();
        var columns = (await grid.ReadAsync<GradebookMatrixLaboratoryDto>()).ToList();
        var cells = (await grid.ReadAsync<GradebookMatrixCellRow>()).ToList();

        var truncated = columns.Count > GradebookMatrixMaxColumns;
        if (truncated)
        {
            var last = columns[GradebookMatrixMaxColumns].LaboratoryId;
            columns.RemoveAt(GradebookMatrixMaxColumns);
            cells.RemoveAll(cell => cell.LaboratoryId == last);
        }

        var cellsByStudent = cells.ToLookup(cell => cell.StudentId);
        var items = students
            .Select(student => student with
            {
                Cells = cellsByStudent[student.StudentId]
                    .Select(cell => new GradebookMatrixCellDto
                    {
                        LaboratoryId = cell.LaboratoryId,
                        ReportId = cell.ReportId,
                        Status = (LaboratoryReportStatus)cell.Status,
                        Points = cell.Points,
                        FlagSubmitted = cell.FlagSubmitted
                    })
                    .ToList()
            })
            .ToList();

        return new TeacherGradebookMatrixResponse
        {
            Laboratories = columns,
            Items = items,
            TotalCount = totalCount,
            Page = request.Page,
            PageSize = request.PageSize,
            LaboratoriesTruncated = truncated,
            MaxColumns = GradebookMatrixMaxColumns
        };
    }

    private sealed record GradebookMatrixCellRow
    {
        public Guid StudentId { get; init; }
        public Guid LaboratoryId { get; init; }
        public Guid? ReportId { get; init; }
        public int Status { get; init; }
        public int? Points { get; init; }
        public bool FlagSubmitted { get; init; }
    }

    /// <inheritdoc />
    public async Task<TeacherGradebookItemDto> UpdateGradebookAsync(
        Guid teacherId,
        Guid studentId,
        UpdateTeacherGradebookRequest request,
        bool includeAll,
        CancellationToken cancellationToken)
    {
        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);

        var hasAccess = await connection.QuerySingleAsync<bool>(new CommandDefinition(
            """
            SELECT EXISTS (
                SELECT 1
                FROM users u
                LEFT JOIN user_groups ug ON ug.user_id = u.id
                WHERE u.id = @StudentId
                  AND u.role = @StudentRole
                  AND (
                      @IncludeAll = true
                      OR EXISTS (
                          SELECT 1
                          FROM teacher_groups tg
                          WHERE tg.teacher_id = @TeacherId
                            AND tg.group_id = ug.group_id
                      )
                  )
            );
            """,
            new
            {
                StudentId = studentId,
                StudentRole = (int)UserRole.Student,
                TeacherId = teacherId,
                IncludeAll = includeAll
            },
            cancellationToken: cancellationToken));

        if (!hasAccess)
        {
            throw new LaboratoryException(ErrorCodes.GradebookNotFound, "Запись ведомости не найдена");
        }

        await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO student_gradebook_records (
                id, student_id, group_id,
                lessons_attended, total_lessons, attendance_percent,
                is_exam_allowed, has_automatic_grade,
                update_date_utc, updated_by_teacher_id
            )
            SELECT
                @Id, @StudentId, ug.group_id,
                @LessonsAttended, @TotalLessons,
                CASE WHEN @TotalLessons > 0
                     THEN ROUND(@LessonsAttended::numeric / @TotalLessons * 100, 2)
                     ELSE 0 END,
                @IsExamAllowed, @HasAutomaticGrade,
                @UpdateDateUtc, @TeacherId
            FROM users u
            LEFT JOIN user_groups ug ON ug.user_id = u.id
            WHERE u.id = @StudentId
            ORDER BY ug.group_id NULLS LAST
            LIMIT 1
            ON CONFLICT (student_id) DO UPDATE
            SET lessons_attended   = EXCLUDED.lessons_attended,
                total_lessons      = EXCLUDED.total_lessons,
                attendance_percent = EXCLUDED.attendance_percent,
                is_exam_allowed    = EXCLUDED.is_exam_allowed,
                has_automatic_grade = EXCLUDED.has_automatic_grade,
                update_date_utc    = EXCLUDED.update_date_utc,
                updated_by_teacher_id = EXCLUDED.updated_by_teacher_id;
            """,
            new
            {
                Id = UUIDNext.Uuid.NewSequential(),
                StudentId = studentId,
                request.LessonsAttended,
                request.TotalLessons,
                request.IsExamAllowed,
                request.HasAutomaticGrade,
                UpdateDateUtc = DateTimeOffset.UtcNow,
                TeacherId = teacherId
            },
            cancellationToken: cancellationToken));

        // Читаем строку именно этого студента: поиск по первой странице давал ложный 404,
        // если студент стоял в ведомости дальше первых 100 строк
        var gradebook = await QueryTeacherGradebookAsync(
            new GetTeacherGradebookRequest { Search = null, Page = 1, PageSize = 100 },
            studentId,
            teacherId,
            includeAll,
            cancellationToken);

        return gradebook.Items.FirstOrDefault(x => x.StudentId == studentId)
               ?? throw new LaboratoryException(ErrorCodes.GradebookNotFound, "Запись ведомости не найдена");
    }

    private static async Task InsertHintsAsync(
        Npgsql.NpgsqlConnection connection,
        System.Data.Common.DbTransaction transaction,
        Guid laboratoryId,
        IEnumerable<LaboratoryHintInputDto> hints,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        foreach (var hint in hints)
        {
            await InsertHintAsync(connection, transaction, laboratoryId, hint, nowUtc, cancellationToken);
        }
    }

    private static Task EnsureProgressStartedAsync(
        Npgsql.NpgsqlConnection connection,
        Guid studentId,
        Guid laboratoryId,
        System.Data.Common.DbTransaction? transaction,
        CancellationToken cancellationToken)
    {
        return connection.ExecuteAsync(
            new CommandDefinition("""
            INSERT INTO laboratory_progress (
                id, laboratory_work_id, student_id, status, started_at_utc, completed_at_utc
            )
            VALUES (
                @Id, @LaboratoryId, @StudentId, @Status, @StartedAtUtc, NULL
            )
            ON CONFLICT (laboratory_work_id, student_id) DO NOTHING;
            """,
            new
            {
                Id = UUIDNext.Uuid.NewSequential(),
                LaboratoryId = laboratoryId,
                StudentId = studentId,
                Status = (int)StudentLaboratoryStatus.InProgress,
                StartedAtUtc = DateTimeOffset.UtcNow
            },
            transaction, cancellationToken: cancellationToken));
    }

    private static Task InsertHintAsync(
        Npgsql.NpgsqlConnection connection,
        System.Data.Common.DbTransaction transaction,
        Guid laboratoryId,
        LaboratoryHintInputDto hint,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        return connection.ExecuteAsync(
            new CommandDefinition("""
            INSERT INTO laboratory_hints (
                id, laboratory_work_id, order_number, title, text,
                penalty_points, create_date_utc, update_date_utc
            )
            VALUES (
                @Id, @LaboratoryId, @OrderNumber, @Title, @Text,
                @PenaltyPoints, @NowUtc, NULL
            );
            """,
            new
            {
                Id = hint.Id ?? UUIDNext.Uuid.NewSequential(),
                LaboratoryId = laboratoryId,
                hint.OrderNumber,
                hint.Title,
                hint.Text,
                hint.PenaltyPoints,
                NowUtc = nowUtc
            },
            transaction, cancellationToken: cancellationToken));
    }

    private static async Task<GetMyLaboratoryReportResponse?> GetMyReportInternalAsync(
        Npgsql.NpgsqlConnection connection,
        Guid studentId,
        Guid laboratoryId,
        CancellationToken cancellationToken)
    {
        var report = await connection.QueryFirstOrDefaultAsync<GetMyLaboratoryReportResponse>(
            new CommandDefinition("""
            SELECT
                id AS "ReportId",
                status AS "Status",
                points AS "Points",
                teacher_comment AS "TeacherComment",
                allow_resubmit AS "AllowResubmit"
            FROM laboratory_reports
            WHERE student_id = @StudentId AND laboratory_work_id = @LaboratoryId;
            """,
            new { StudentId = studentId, LaboratoryId = laboratoryId }, cancellationToken: cancellationToken));

        if (report is null)
        {
            return null;
        }

        var versions = (await connection.QueryAsync<LaboratoryReportVersionDto>(
            new CommandDefinition("""
            SELECT
                id AS "VersionId",
                version_number AS "VersionNumber",
                original_file_name AS "OriginalFileName",
                file_size_bytes AS "FileSizeBytes",
                content_type AS "ContentType",
                status AS "Status",
                points AS "Points",
                teacher_comment AS "TeacherComment",
                create_date_utc AS "CreateDateUtc",
                checked_by_teacher_id AS "CheckedByTeacherId",
                NULL AS "CheckedByTeacherFullName",
                checked_date_utc AS "CheckedDateUtc",
                '/public/api/v1/laboratories/' || @LaboratoryId || '/reports/my/versions/' || id || '/file' AS "FileDownloadUrl"
            FROM laboratory_report_versions
            WHERE laboratory_report_id = @ReportId
            ORDER BY version_number DESC;
            """,
            new { report.ReportId, LaboratoryId = laboratoryId }, cancellationToken: cancellationToken))).ToList();

        return report with { Versions = versions };
    }

    private static string GetDifficultyName(LaboratoryDifficulty difficulty)
    {
        return difficulty switch
        {
            LaboratoryDifficulty.Easy => "Легкая",
            LaboratoryDifficulty.Medium => "Средняя",
            LaboratoryDifficulty.Hard => "Сложная",
            _ => difficulty.ToString()
        };
    }

    private static string GetStudentStatusName(StudentLaboratoryStatus status)
    {
        return status switch
        {
            StudentLaboratoryStatus.NotStarted => "Не начата",
            StudentLaboratoryStatus.InProgress => "В работе",
            StudentLaboratoryStatus.PendingReview => "Ожидает проверки",
            StudentLaboratoryStatus.Accepted => "Принята",
            StudentLaboratoryStatus.RevisionRequired => "Нужна доработка",
            _ => status.ToString()
        };
    }

    private sealed record ReportStateDbModel
    {
        public Guid Id { get; init; }
        public LaboratoryReportStatus Status { get; init; }
        public int CurrentVersionNumber { get; init; }
        public bool AllowResubmit { get; init; }
    }

    private sealed record ReviewReportDbModel
    {
        public Guid ReportId { get; init; }
        public Guid StudentId { get; init; }
        public Guid LaboratoryId { get; init; }
        public int CurrentVersionNumber { get; init; }
        public LaboratoryReportStatus Status { get; init; }
        public int MaxPoints { get; init; }
        public string LaboratoryWorkTitle { get; init; } = string.Empty;
    }

    /// <inheritdoc />
    public Task<IReadOnlyCollection<Guid>> GetStudentIdsForTeacherAsync(
        Guid teacherId,
        CancellationToken cancellationToken)
    {
        const string sql = """
                               SELECT DISTINCT ug.user_id
                               FROM teacher_groups tg
                               JOIN user_groups ug ON ug.group_id = tg.group_id
                               JOIN users u ON u.id = ug.user_id AND u.role = @StudentRole
                               WHERE tg.teacher_id = @TeacherId
                           """;

        return _connection.QueryAsync<Guid>(sql, new { TeacherId = teacherId, StudentRole = (int)UserRole.Student }, cancellationToken);
    }

    public Task<IReadOnlyCollection<Guid>> GetTeacherIdsForStudentAsync(
        Guid studentId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT DISTINCT tg.teacher_id
            FROM user_groups ug
            JOIN teacher_groups tg ON tg.group_id = ug.group_id
            WHERE ug.user_id = @StudentId
            """;

        return _connection.QueryAsync<Guid>(sql, new { StudentId = studentId }, cancellationToken);
    }

    public async Task<string?> GetLaboratoryTitleAsync(
        Guid laboratoryId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT lw.title
            FROM laboratory_works lw
            WHERE lw.id = @LaboratoryId AND lw.delete_date_utc IS NULL
            """;

        return await _connection.QueryFirstOrDefaultAsync<string>(
            sql, new { LaboratoryId = laboratoryId }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<GradebookExportRowDto>> GetTeacherGradebookForExportAsync(
        Guid teacherId,
        bool includeAll,
        int limit,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
                u.full_name AS "FullName",
                COALESCE(g.name, '') AS "GroupName",
                COALESCE(SUM(CASE WHEN r.status = 4 THEN r.points ELSE 0 END), 0)::int AS "TotalPoints"
            FROM users u
            LEFT JOIN user_groups ug ON ug.user_id = u.id
            LEFT JOIN groups g ON g.id = ug.group_id
            LEFT JOIN student_gradebook_records sgr ON sgr.student_id = u.id
            LEFT JOIN laboratory_reports r ON r.student_id = u.id
                AND EXISTS (
                    SELECT 1
                    FROM laboratory_works lw
                    WHERE lw.id = r.laboratory_work_id
                      AND lw.is_published = true
                      AND lw.delete_date_utc IS NULL
                      AND (@IncludeAll = true OR lw.created_by_teacher_id = @TeacherId)
                      AND (NOT lw.restrict_to_groups OR EXISTS (
                          SELECT 1 FROM laboratory_groups lg JOIN user_groups aug ON aug.group_id = lg.group_id
                          WHERE lg.laboratory_work_id = lw.id AND aug.user_id = u.id
                      ))
                )
            WHERE u.role = @StudentRole
              AND (
                  @IncludeAll = true
                  OR EXISTS (
                      SELECT 1
                      FROM teacher_groups tg
                      WHERE tg.teacher_id = @TeacherId
                        AND tg.group_id = ug.group_id
                  )
              )
            GROUP BY u.id, u.full_name, g.name
            ORDER BY g.name, u.full_name, u.id
            LIMIT @Limit
            """;

        var result = await _connection.QueryAsync<GradebookExportRowDto>(
            sql,
            new { TeacherId = teacherId, IncludeAll = includeAll, StudentRole = (int)UserRole.Student, Limit = limit },
            cancellationToken);

        return result;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<string>> GetDistinctBlocksAsync(Guid teacherId, bool includeAll, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT DISTINCT block
            FROM laboratory_works
            WHERE delete_date_utc IS NULL
              AND (@IncludeAll = true OR created_by_teacher_id = @TeacherId)
            ORDER BY block
            """;

        var result = await _connection.QueryAsync<string>(
            sql,
            new { TeacherId = teacherId, IncludeAll = includeAll },
            cancellationToken);

        return result.ToList();
    }

    private sealed record GradebookRecordDbModel
    {
        public decimal AttendancePercent { get; init; }
        public bool IsExamAllowed { get; init; }
        public bool HasAutomaticGrade { get; init; }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<LaboratoryDeadlineDto>> GetDeadlinesAsync(Guid userId, UserRole role,
        DateTimeOffset from, DateTimeOffset to, int limit, CancellationToken cancellationToken)
    {
        // Окно читается по частичному индексу ix_laboratory_works_deadline (только работы со сроком, не удалённые
        // и не архивные) в порядке срока; права — те же условия, что у списков студента и преподавателя
        const string sql = """
            SELECT lw.id AS "LaboratoryId", lw.title AS "Title", lw.block AS "Block", lw.deadline_at_utc AS "DeadlineAtUtc"
            FROM laboratory_works lw
            WHERE lw.deadline_at_utc IS NOT NULL AND lw.delete_date_utc IS NULL AND lw.archived_at_utc IS NULL
              AND lw.deadline_at_utc >= @From AND lw.deadline_at_utc < @To
              AND (
                  (@Role = 0 AND lw.is_published AND (NOT lw.restrict_to_groups OR EXISTS (
                      SELECT 1 FROM laboratory_groups lg JOIN user_groups ug ON ug.group_id = lg.group_id
                      WHERE lg.laboratory_work_id = lw.id AND ug.user_id = @UserId)))
                  OR (@Role = 1 AND (lw.created_by_teacher_id = @UserId OR EXISTS (
                      SELECT 1 FROM laboratory_groups lg JOIN teacher_groups tg ON tg.group_id = lg.group_id
                      WHERE lg.laboratory_work_id = lw.id AND tg.teacher_id = @UserId)))
                  OR @Role >= 2
              )
            ORDER BY lw.deadline_at_utc, lw.id
            LIMIT @Limit;
            """;

        var rows = await _connection.QueryAsync<LaboratoryDeadlineDto>(sql,
            new { UserId = userId, Role = (int)role, From = from, To = to, Limit = limit }, cancellationToken);
        return rows.ToList();
    }
}
