using Application.Abstractions.Services.Laboratories;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.DTO.Laboratories;
using Dapper;
using Domain.User.Enums;
using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Exceptions;

namespace Infrastructure.Repositories;

/// <inheritdoc />
public sealed class LaboratoryLifecycleRepository : ILaboratoryLifecycleRepository
{
    private readonly IAsyncDbConnection _connection;

    public LaboratoryLifecycleRepository(IAsyncDbConnection connection)
    {
        _connection = connection;
    }

    /// <inheritdoc />
    public Task<IReadOnlyCollection<LaboratoryCopySource>> GetCopySourcesAsync(
        IReadOnlyCollection<Guid>? laboratoryIds,
        string? block,
        int limit,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken)
    {
        // Список — по первичному ключу, блок — по ix_laboratory_works_active_teacher_order / block
        const string sql = """
            SELECT
                id AS "Id",
                title AS "Title",
                has_flag AS "HasFlag",
                flag_mode AS "FlagMode",
                flag_secret_encrypted AS "FlagSecretProtected",
                deadline_at_utc AS "DeadlineAtUtc"
            FROM laboratory_works
            WHERE delete_date_utc IS NULL
              AND (@IncludeAll = true OR created_by_teacher_id = @TeacherId)
              AND (@UseIds = false OR id = ANY(@Ids))
              AND (@Block IS NULL OR block = @Block)
            ORDER BY sort_order, title, id
            LIMIT @Limit;
            """;

        var ids = laboratoryIds?.Distinct().ToArray() ?? [];

        return _connection.QueryAsync<LaboratoryCopySource>(
            sql,
            new
            {
                TeacherId = teacherId,
                IncludeAll = includeAll,
                UseIds = laboratoryIds is not null,
                Ids = ids,
                Block = block,
                Limit = limit
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<LaboratoryCopyReplay?> FindCopyOperationAsync(
        Guid userId,
        string idempotencyKey,
        DateTimeOffset notBeforeUtc,
        CancellationToken cancellationToken)
        => _connection.QueryFirstOrDefaultAsync<LaboratoryCopyReplay>(
            """
            SELECT request_hash AS "RequestHash", response_json::text AS "ResponseJson"
            FROM laboratory_copy_operations
            WHERE user_id = @UserId AND idempotency_key = @Key AND created_at_utc >= @NotBefore;
            """,
            new { UserId = userId, Key = idempotencyKey, NotBefore = notBeforeUtc },
            cancellationToken);

    /// <inheritdoc />
    public async Task<LaboratoryCopyCommitResult> CommitCopyAsync(
        LaboratoryCopyPlan plan,
        DateTimeOffset idempotencyNotBeforeUtc,
        CancellationToken cancellationToken)
    {
        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        if (plan.IdempotencyKey is { } key)
        {
            // Параллельный запрос с тем же ключом ждёт на уникальном ключе до фиксации первого и получает его ответ;
            // запись старше окна идемпотентности занимается заново
            var claimed = await connection.QueryFirstOrDefaultAsync<bool?>(new CommandDefinition(
                """
                INSERT INTO laboratory_copy_operations (user_id, idempotency_key, request_hash, response_json, created_at_utc)
                VALUES (@UserId, @Key, @Hash, CAST(@Json AS jsonb), @NowUtc)
                ON CONFLICT (user_id, idempotency_key) DO UPDATE
                    SET request_hash = EXCLUDED.request_hash,
                        response_json = EXCLUDED.response_json,
                        created_at_utc = EXCLUDED.created_at_utc
                    WHERE laboratory_copy_operations.created_at_utc < @NotBefore
                RETURNING true;
                """,
                new
                {
                    plan.UserId,
                    Key = key,
                    Hash = plan.RequestHash,
                    Json = plan.ResponseJson,
                    plan.NowUtc,
                    NotBefore = idempotencyNotBeforeUtc
                },
                transaction,
                cancellationToken: cancellationToken));

            if (claimed is null)
            {
                var replay = await connection.QuerySingleAsync<LaboratoryCopyReplay>(new CommandDefinition(
                    """
                    SELECT request_hash AS "RequestHash", response_json::text AS "ResponseJson"
                    FROM laboratory_copy_operations
                    WHERE user_id = @UserId AND idempotency_key = @Key;
                    """,
                    new { plan.UserId, Key = key },
                    transaction,
                    cancellationToken: cancellationToken));
                await transaction.RollbackAsync(cancellationToken);

                return new LaboratoryCopyCommitResult { Replay = replay };
            }
        }

        var items = plan.Items.ToArray();
        var sourceIds = items.Select(x => x.SourceId).ToArray();
        var newIds = items.Select(x => x.NewId).ToArray();
        var groupIds = plan.GroupIds.Distinct().ToArray();

        // Состав копии: условие, описание, блок, сложность, баллы, стенд, флаг (тот же хэш, шаблон, секрет из плана).
        // Не копируются попытки, отчёты, оценки, прогресс и комментарии — они в других таблицах
        var inserted = await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO laboratory_works (
                id, title, short_description, description, narrative, goal,
                environment_url, credentials, difficulty, block, max_points,
                has_flag, expected_flag_hash, created_by_teacher_id, is_published, sort_order,
                deadline_at_utc, create_date_utc, update_date_utc, delete_date_utc,
                flag_mode, flag_template, flag_secret_encrypted,
                restrict_to_groups, archived_at_utc, source_laboratory_id
            )
            SELECT
                m.new_id, m.title, s.short_description, s.description, s.narrative, s.goal,
                s.environment_url, s.credentials, s.difficulty, s.block, s.max_points,
                s.has_flag, s.expected_flag_hash, COALESCE(s.created_by_teacher_id, @FallbackAuthorId), @Publish, s.sort_order,
                m.deadline_at_utc, @NowUtc, NULL, NULL,
                s.flag_mode, s.flag_template, m.flag_secret,
                @Restricted, NULL, s.id
            FROM unnest(@SourceIds::uuid[], @NewIds::uuid[], @Titles::text[], @Deadlines::timestamptz[], @Secrets::text[])
                AS m(source_id, new_id, title, deadline_at_utc, flag_secret)
            JOIN laboratory_works s ON s.id = m.source_id AND s.delete_date_utc IS NULL;

            INSERT INTO laboratory_hints (id, laboratory_work_id, order_number, title, text, penalty_points, create_date_utc, update_date_utc)
            SELECT gen_random_uuid(), m.new_id, h.order_number, h.title, h.text, h.penalty_points, @NowUtc, NULL
            FROM unnest(@SourceIds::uuid[], @NewIds::uuid[]) AS m(source_id, new_id)
            JOIN laboratory_hints h ON h.laboratory_work_id = m.source_id;

            INSERT INTO laboratory_groups (laboratory_work_id, group_id)
            SELECT n.id, g.id
            FROM unnest(@NewIds::uuid[]) AS n(id)
            CROSS JOIN unnest(@GroupIds::uuid[]) AS g(id);

            -- Методичка копии ссылается на тот же объект; FOR SHARE: замена методички источника дождётся копии
            -- и не удалит объект, на который уже ссылается копия
            INSERT INTO laboratory_manuals (laboratory_work_id, id, storage_path, file_name, content_type, size_bytes, uploaded_at_utc, uploaded_by)
            SELECT m.new_id, lm.id, lm.storage_path, lm.file_name, lm.content_type, lm.size_bytes, lm.uploaded_at_utc, lm.uploaded_by
            FROM unnest(@SourceIds::uuid[], @NewIds::uuid[]) AS m(source_id, new_id)
            JOIN laboratory_manuals lm ON lm.laboratory_work_id = m.source_id
            FOR SHARE OF lm;
            """,
            new
            {
                plan.FallbackAuthorId,
                plan.Publish,
                plan.NowUtc,
                Restricted = groupIds.Length > 0,
                SourceIds = sourceIds,
                NewIds = newIds,
                Titles = items.Select(x => x.Title).ToArray(),
                Deadlines = items.Select(x => x.DeadlineAtUtc?.UtcDateTime).ToArray(),
                Secrets = items.Select(x => x.FlagSecretProtected).ToArray(),
                GroupIds = groupIds
            },
            transaction,
            cancellationToken: cancellationToken));

        var copied = await connection.QuerySingleAsync<int>(new CommandDefinition(
            "SELECT COUNT(*)::int FROM laboratory_works WHERE id = ANY(@NewIds);",
            new { NewIds = newIds },
            transaction,
            cancellationToken: cancellationToken));

        if (inserted <= 0 || copied != newIds.Length)
        {
            // Источник удалили между проверкой и записью: ничего не записываем
            throw new LaboratoryException(ErrorCodes.LaboratoryNotFound, "Лабораторная работа не найдена");
        }

        IReadOnlyCollection<LaboratoryCopyNotificationRecipient> recipients = [];

        if (plan.Publish && plan.Notification is { } notification)
        {
            // Студенты выбранных групп или групп автора (для работ без ограничения) — один запрос
            recipients = (await connection.QueryAsync<LaboratoryCopyNotificationRecipient>(new CommandDefinition(
                """
                INSERT INTO notifications (id, user_id, calendar_event_id, title, message, is_read, created_at_utc)
                SELECT gen_random_uuid(), r.user_id, NULL, @Title, @Message, false, @NowUtc
                FROM (
                    SELECT ug.user_id
                    FROM laboratory_groups lg
                    JOIN user_groups ug ON ug.group_id = lg.group_id
                    WHERE lg.laboratory_work_id = ANY(@NewIds)
                    UNION
                    SELECT ug.user_id
                    FROM laboratory_works lw
                    JOIN teacher_groups tg ON tg.teacher_id = lw.created_by_teacher_id
                    JOIN user_groups ug ON ug.group_id = tg.group_id
                    WHERE lw.id = ANY(@NewIds) AND NOT lw.restrict_to_groups
                ) r
                JOIN users u ON u.id = r.user_id AND u.role = @StudentRole
                RETURNING id AS "NotificationId", user_id AS "UserId";
                """,
                new
                {
                    notification.Title,
                    notification.Message,
                    plan.NowUtc,
                    NewIds = newIds,
                    StudentRole = (int)UserRole.Student
                },
                transaction,
                cancellationToken: cancellationToken))).ToList();
        }

        await transaction.CommitAsync(cancellationToken);

        return new LaboratoryCopyCommitResult { Recipients = recipients };
    }

    /// <inheritdoc />
    public async Task<DateTimeOffset?> ArchiveAsync(
        Guid laboratoryId,
        Guid teacherId,
        bool includeAll,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var row = await _connection.QueryFirstOrDefaultAsync<RemoveRow>(
            """
            UPDATE laboratory_works
            SET archived_at_utc = COALESCE(archived_at_utc, @NowUtc),
                update_date_utc = CASE WHEN archived_at_utc IS NULL THEN @NowUtc ELSE update_date_utc END
            WHERE id = @LaboratoryId
              AND delete_date_utc IS NULL
              AND (@IncludeAll = true OR created_by_teacher_id = @TeacherId)
            RETURNING true AS "HasData", archived_at_utc AS "ArchivedAtUtc";
            """,
            new { LaboratoryId = laboratoryId, TeacherId = teacherId, IncludeAll = includeAll, NowUtc = nowUtc },
            cancellationToken);

        return row?.ArchivedAtUtc;
    }

    /// <inheritdoc />
    public async Task<bool> UnarchiveAsync(
        Guid laboratoryId,
        Guid teacherId,
        bool includeAll,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var result = await _connection.QueryFirstOrDefaultAsync<bool?>(
            """
            UPDATE laboratory_works
            SET archived_at_utc = NULL,
                update_date_utc = CASE WHEN archived_at_utc IS NULL THEN update_date_utc ELSE @NowUtc END
            WHERE id = @LaboratoryId
              AND delete_date_utc IS NULL
              AND (@IncludeAll = true OR created_by_teacher_id = @TeacherId)
            RETURNING true;
            """,
            new { LaboratoryId = laboratoryId, TeacherId = teacherId, IncludeAll = includeAll, NowUtc = nowUtc },
            cancellationToken);

        return result == true;
    }

    /// <inheritdoc />
    public async Task<LaboratoryRemoveResult> DeleteOrArchiveAsync(
        Guid laboratoryId,
        Guid teacherId,
        bool includeAll,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        // Связанные данные ищутся по индексам laboratory_work_id: отчёты, попытки, открытые подсказки, прогресс
        var row = await _connection.QueryFirstOrDefaultAsync<RemoveRow>(
            """
            WITH target AS (
                SELECT lw.id
                FROM laboratory_works lw
                WHERE lw.id = @LaboratoryId
                  AND lw.delete_date_utc IS NULL
                  AND (@IncludeAll = true OR lw.created_by_teacher_id = @TeacherId)
                FOR UPDATE
            ),
            usage AS (
                SELECT t.id,
                       EXISTS (SELECT 1 FROM laboratory_reports r WHERE r.laboratory_work_id = t.id)
                       OR EXISTS (SELECT 1 FROM laboratory_flag_attempts fa WHERE fa.laboratory_work_id = t.id)
                       OR EXISTS (SELECT 1 FROM student_laboratory_hints sh WHERE sh.laboratory_work_id = t.id)
                       OR EXISTS (SELECT 1 FROM laboratory_progress lp WHERE lp.laboratory_work_id = t.id) AS has_data
                FROM target t
            )
            UPDATE laboratory_works lw
            SET delete_date_utc = CASE WHEN u.has_data THEN NULL ELSE @NowUtc END,
                is_published = CASE WHEN u.has_data THEN lw.is_published ELSE false END,
                archived_at_utc = CASE WHEN u.has_data THEN COALESCE(lw.archived_at_utc, @NowUtc) ELSE lw.archived_at_utc END,
                update_date_utc = @NowUtc
            FROM usage u
            WHERE lw.id = u.id
            RETURNING u.has_data AS "HasData", lw.archived_at_utc AS "ArchivedAtUtc";
            """,
            new { LaboratoryId = laboratoryId, TeacherId = teacherId, IncludeAll = includeAll, NowUtc = nowUtc },
            cancellationToken);

        var result = row switch
        {
            null => new LaboratoryRemoveResult(LaboratoryRemoveOutcome.NotFound, null),
            { HasData: true } => new LaboratoryRemoveResult(LaboratoryRemoveOutcome.Archived, row.ArchivedAtUtc),
            _ => new LaboratoryRemoveResult(LaboratoryRemoveOutcome.Deleted, null)
        };

        return result;
    }

    private sealed record RemoveRow
    {
        public bool HasData { get; init; }

        public DateTimeOffset? ArchivedAtUtc { get; init; }
    }
}
