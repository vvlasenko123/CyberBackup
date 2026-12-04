using Application.Abstractions.Services.Questions.Contracts;
using Application.DTO.Laboratories;
using Application.DTO.Questions;
using Dapper;
using Domain.Questions.Enums;
using Domain.User.Enums;
using Infrastructure.Database.Connection.Contracts;

namespace Infrastructure.Repositories;

/// <inheritdoc />
public sealed class QuestionRepository : IQuestionRepository
{
    private readonly IAsyncDbConnection _connection;

    public QuestionRepository(IAsyncDbConnection connection)
    {
        _connection = connection;
    }

    public async Task<IReadOnlyCollection<QuestionListItemDto>> GetMyQuestionsAsync(
        Guid studentId, CancellationToken ct)
    {
        var items = await _connection.QueryAsync<QuestionListItemDto>(
            """
            SELECT
                id AS "Id",
                laboratory_id AS "LaboratoryId",
                laboratory_title AS "LaboratoryTitle",
                description AS "Description",
                status AS "Status",
                created_at_utc AS "CreatedAtUtc"
            FROM questions
            WHERE student_id = @StudentId
            ORDER BY created_at_utc DESC;
            """,
            new { StudentId = studentId },
            ct);

        return items.ToList();
    }

    public async Task<Application.DTO.Laboratories.PagedResultDto<QuestionListItemDto>> GetMyQuestionsPageAsync(
        Guid studentId, Application.DTO.PageQuery page, CancellationToken ct)
    {
        // ix_questions_student_created: и счётчик, и страница читаются по индексу студента в порядке даты
        const string sql = """
            SELECT COUNT(*) FROM questions WHERE student_id = @StudentId;
            SELECT
                id AS "Id",
                laboratory_id AS "LaboratoryId",
                laboratory_title AS "LaboratoryTitle",
                description AS "Description",
                status AS "Status",
                created_at_utc AS "CreatedAtUtc"
            FROM questions
            WHERE student_id = @StudentId
            ORDER BY created_at_utc DESC, id DESC
            OFFSET @Offset LIMIT @Limit;
            """;

        await using var connection = await _connection.CreateConnectionAsync(ct);
        using var grid = await connection.QueryMultipleAsync(new CommandDefinition(sql,
            new { StudentId = studentId, page.Offset, Limit = page.PageSize }, cancellationToken: ct));
        var total = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<QuestionListItemDto>()).ToList();
        return new(items, total, page.Page, page.PageSize);
    }

    public async Task<QuestionDetailDto?> GetQuestionDetailAsync(
        Guid questionId, Guid requesterId, CancellationToken ct)
    {
        await using var connection = await _connection.CreateConnectionAsync(ct);

        var question = await connection.QueryFirstOrDefaultAsync<QuestionDetailDbModel>(
            """
            SELECT
                q.id AS "Id",
                u.full_name AS "StudentFullName",
                g.name AS "StudentGroupName",
                q.laboratory_id AS "LaboratoryId",
                q.student_id AS "StudentId",
                q.laboratory_title AS "LaboratoryTitle",
                q.description AS "Description",
                q.status AS "Status",
                q.created_at_utc AS "CreatedAtUtc"
            FROM questions q
            JOIN users u ON u.id = q.student_id
            LEFT JOIN user_groups ug ON ug.user_id = u.id
            LEFT JOIN groups g ON g.id = ug.group_id
            WHERE q.id = @QuestionId AND q.student_id = @RequesterId
            LIMIT 1;
            """,
            new { QuestionId = questionId, RequesterId = requesterId });

        if (question is null) return null;

        return await AttachMessagesAsync(connection, question);
    }

    public async Task<QuestionDetailDto?> GetQuestionDetailForTeacherAsync(
        Guid questionId, Guid teacherId, bool includeAll, CancellationToken ct)
    {
        await using var connection = await _connection.CreateConnectionAsync(ct);

        var question = await connection.QueryFirstOrDefaultAsync<QuestionDetailDbModel>(
            """
            SELECT
                q.id AS "Id",
                u.full_name AS "StudentFullName",
                g.name AS "StudentGroupName",
                q.laboratory_id AS "LaboratoryId",
                q.student_id AS "StudentId",
                q.laboratory_title AS "LaboratoryTitle",
                q.description AS "Description",
                q.status AS "Status",
                q.created_at_utc AS "CreatedAtUtc"
            FROM questions q
            JOIN users u ON u.id = q.student_id
            LEFT JOIN user_groups ug ON ug.user_id = u.id
            LEFT JOIN groups g ON g.id = ug.group_id
            WHERE q.id = @QuestionId
              AND (
                  @IncludeAll = true
                  OR EXISTS (
                      SELECT 1 FROM teacher_groups tg
                      WHERE tg.teacher_id = @TeacherId AND tg.group_id = ug.group_id
                  )
              )
            LIMIT 1;
            """,
            new { QuestionId = questionId, TeacherId = teacherId, IncludeAll = includeAll });

        if (question is null) return null;

        return await AttachMessagesAsync(connection, question);
    }

    public async Task<CreatedQuestionDto?> CreateQuestionAsync(
        Guid studentId, CreateQuestionRequest request, CancellationToken ct)
    {
        var id = UUIDNext.Uuid.NewSequential();
        var parameters = new
        {
            Id = id,
            StudentId = studentId,
            request.LaboratoryId,
            request.LaboratoryTitle,
            request.Description,
            Status = (int)QuestionStatus.Open,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };

        if (request.LaboratoryId is null)
        {
            await _connection.ExecuteAsync(
                """
                INSERT INTO questions (id, student_id, laboratory_title, description, status, created_at_utc)
                VALUES (@Id, @StudentId, @LaboratoryTitle, @Description, @Status, @CreatedAtUtc);
                """,
                parameters,
                ct);
            return new CreatedQuestionDto(id, request.LaboratoryTitle);
        }

        // Те же условия доступа, что у карточки работы студента (CanAccessLaboratoryAsync): опубликована, не удалена,
        // не в архиве, назначена его группе. Название — из работы, а не от клиента
        var title = await _connection.QueryFirstOrDefaultAsync<string?>(
            """
            INSERT INTO questions (id, student_id, laboratory_id, laboratory_title, description, status, created_at_utc)
            SELECT @Id, @StudentId, lw.id, lw.title, @Description, @Status, @CreatedAtUtc
            FROM laboratory_works lw
            WHERE lw.id = @LaboratoryId AND lw.is_published AND lw.delete_date_utc IS NULL AND lw.archived_at_utc IS NULL
              AND (NOT lw.restrict_to_groups OR EXISTS (
                  SELECT 1 FROM laboratory_groups lg JOIN user_groups ug ON ug.group_id = lg.group_id
                  WHERE lg.laboratory_work_id = lw.id AND ug.user_id = @StudentId
              ))
            RETURNING laboratory_title;
            """,
            parameters,
            ct);

        return title is null ? null : new CreatedQuestionDto(id, title);
    }

    public async Task<bool> CloseQuestionAsync(Guid questionId, Guid studentId, CancellationToken ct)
    {
        var affected = await _connection.ExecuteAsync(
            """
            UPDATE questions
            SET status = @ClosedStatus
            WHERE id = @QuestionId AND student_id = @StudentId AND status != @ClosedStatus;
            """,
            new
            {
                QuestionId = questionId,
                StudentId = studentId,
                ClosedStatus = (int)QuestionStatus.Closed
            },
            ct);

        return affected > 0;
    }

    public async Task<PagedResultDto<TeacherQuestionListItemDto>> GetTeacherQuestionsAsync(
        GetTeacherQuestionsRequest request, Guid teacherId, bool includeAll, CancellationToken ct)
    {
        const string sql = """
                           SELECT COUNT(*)
                           FROM questions q
                           JOIN users u ON u.id = q.student_id
                           LEFT JOIN user_groups ug ON ug.user_id = u.id
                           LEFT JOIN groups g ON g.id = ug.group_id
                           WHERE (
                               @IncludeAll = true
                               OR EXISTS (
                                   SELECT 1 FROM teacher_groups tg
                                   WHERE tg.teacher_id = @TeacherId AND tg.group_id = ug.group_id
                               )
                           )
                           AND (@Status IS NULL OR q.status = @Status)
                           AND (@LaboratoryTitle IS NULL OR LOWER(q.laboratory_title) LIKE LOWER('%' || @LaboratoryTitle || '%'))
                           AND (@LaboratoryId::uuid IS NULL OR q.laboratory_id = @LaboratoryId)
                           AND (@Search IS NULL OR LOWER(u.full_name) LIKE LOWER('%' || @Search || '%') OR g.name ILIKE @Search);

                           SELECT
                               q.id AS "Id",
                               u.full_name AS "StudentFullName",
                               g.name AS "GroupName",
                               q.laboratory_id AS "LaboratoryId",
                               q.laboratory_title AS "LaboratoryTitle",
                               q.description AS "Description",
                               q.status AS "Status",
                               q.created_at_utc AS "CreatedAtUtc"
                           FROM questions q
                           JOIN users u ON u.id = q.student_id
                           LEFT JOIN user_groups ug ON ug.user_id = u.id
                           LEFT JOIN groups g ON g.id = ug.group_id
                           WHERE (
                               @IncludeAll = true
                               OR EXISTS (
                                   SELECT 1 FROM teacher_groups tg
                                   WHERE tg.teacher_id = @TeacherId AND tg.group_id = ug.group_id
                               )
                           )
                           AND (@Status IS NULL OR q.status = @Status)
                           AND (@LaboratoryTitle IS NULL OR LOWER(q.laboratory_title) LIKE LOWER('%' || @LaboratoryTitle || '%'))
                           AND (@LaboratoryId::uuid IS NULL OR q.laboratory_id = @LaboratoryId)
                           AND (@Search IS NULL OR LOWER(u.full_name) LIKE LOWER('%' || @Search || '%') OR g.name ILIKE @Search)
                           ORDER BY q.created_at_utc DESC
                           OFFSET @Offset LIMIT @PageSize;
                           """;

        await using var connection = await _connection.CreateConnectionAsync(ct);
        using var grid = await connection.QueryMultipleAsync(sql, new
        {
            TeacherId = teacherId,
            IncludeAll = includeAll,
            Status = (int?)request.Status,
            request.LaboratoryTitle,
            request.LaboratoryId,
            request.Search,
            Offset = (request.Page - 1) * request.PageSize,
            request.PageSize
        });

        var totalCount = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<TeacherQuestionListItemDto>()).ToList();

        return new PagedResultDto<TeacherQuestionListItemDto>(items, totalCount, request.Page, request.PageSize);
    }

    public async Task<(QuestionMessageWriteResult Result, Guid StudentId)> ReplyToQuestionAsync(
        Guid questionId, Guid teacherId, bool includeAll, ReplyToQuestionRequest request, CancellationToken ct)
    {
        await using var connection = await _connection.CreateConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var question = await connection.QueryFirstOrDefaultAsync<(Guid Id, Guid StudentId, int Status)>(
            """
            SELECT q.id AS "Id", q.student_id AS "StudentId", q.status AS "Status"
            FROM questions q
            JOIN users u ON u.id = q.student_id
            LEFT JOIN user_groups ug ON ug.user_id = u.id
            WHERE q.id = @QuestionId
              AND q.status != @ClosedStatus
              AND (
                  @IncludeAll = true
                  OR EXISTS (
                      SELECT 1 FROM teacher_groups tg
                      WHERE tg.teacher_id = @TeacherId AND tg.group_id = ug.group_id
                  )
              )
            LIMIT 1
            FOR UPDATE OF q;
            """,
            new
            {
                QuestionId = questionId,
                TeacherId = teacherId,
                IncludeAll = includeAll,
                ClosedStatus = (int)QuestionStatus.Closed
            },
            transaction);

        if (question == default) return (QuestionMessageWriteResult.NotFound, Guid.Empty);

        var replyId = UUIDNext.Uuid.NewSequential();
        if (!await ClaimMessageRequestAsync(connection, transaction, teacherId, request.IdempotencyKey, replyId, ct))
            return (QuestionMessageWriteResult.Duplicate, Guid.Empty);
        // Вставляем новое сообщение (не upsert — разрешены несколько сообщений)
        await connection.ExecuteAsync(
            """
            INSERT INTO question_replies (id, question_id, sender_id, is_from_teacher, content, created_at_utc)
            VALUES (@Id, @QuestionId, @SenderId, true, @Content, @NowUtc);
            """,
            new
            {
                Id = replyId,
                QuestionId = questionId,
                SenderId = teacherId,
                request.Content,
                NowUtc = DateTimeOffset.UtcNow
            },
            transaction);

        // Статус «Отвечен» ставим только при первом ответе преподавателя
        if (question.Status == (int)QuestionStatus.Open)
        {
            await connection.ExecuteAsync(
                "UPDATE questions SET status = @Status WHERE id = @QuestionId;",
                new { Status = (int)QuestionStatus.Answered, QuestionId = questionId },
                transaction);
        }

        await SaveAttachmentsAsync(connection, transaction, replyId, request.Attachments, ct);
        await transaction.CommitAsync(ct);

        return (QuestionMessageWriteResult.Saved, question.StudentId);
    }

    public async Task<QuestionMessageWriteResult> SendStudentMessageAsync(
        Guid questionId, Guid studentId, ReplyToQuestionRequest request, CancellationToken ct)
    {
        await using var connection = await _connection.CreateConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var lockedId = await connection.ExecuteScalarAsync<Guid?>(
            """
            SELECT id FROM questions
            WHERE id = @QuestionId AND student_id = @StudentId AND status != @ClosedStatus
            LIMIT 1
            FOR UPDATE;
            """,
            new { QuestionId = questionId, StudentId = studentId, ClosedStatus = (int)QuestionStatus.Closed },
            transaction);

        if (lockedId is null) return QuestionMessageWriteResult.NotFound;
        var replyId = UUIDNext.Uuid.NewSequential();
        if (!await ClaimMessageRequestAsync(connection, transaction, studentId, request.IdempotencyKey, replyId, ct))
            return QuestionMessageWriteResult.Duplicate;

        await connection.ExecuteAsync(
            """
            INSERT INTO question_replies (id, question_id, sender_id, is_from_teacher, content, created_at_utc)
            VALUES (@Id, @QuestionId, @SenderId, false, @Content, @NowUtc);
            """,
            new
            {
                Id = replyId,
                QuestionId = questionId,
                SenderId = studentId,
                request.Content,
                NowUtc = DateTimeOffset.UtcNow
            },
            transaction);

        await SaveAttachmentsAsync(connection, transaction, replyId, request.Attachments, ct);
        await transaction.CommitAsync(ct);
        return QuestionMessageWriteResult.Saved;
    }

    public async Task<bool> IsMessageRequestKnownAsync(Guid authorId, string idempotencyKey, CancellationToken ct)
        // Точечный поиск по первичному ключу (author_id, idempotency_key)
        => await _connection.QueryFirstOrDefaultAsync<bool>("""
            SELECT EXISTS (
                SELECT 1 FROM question_message_requests
                WHERE author_id = @AuthorId AND idempotency_key = @Key AND created_at_utc >= @NotBeforeUtc
            );
            """, new { AuthorId = authorId, Key = idempotencyKey, NotBeforeUtc = DateTimeOffset.UtcNow - MessageRequestRetention }, ct);

    /// <summary>
    /// Срок хранения ключа идемпотентности сообщения
    /// </summary>
    internal static readonly TimeSpan MessageRequestRetention = TimeSpan.FromHours(24);

    /// <summary>
    /// Занять ключ идемпотентности в транзакции сообщения. false — ключ уже занят принятой отправкой (повтор).
    /// Параллельный повтор ждёт фиксации первой транзакции на уникальном ключе и получает false;
    /// если первая откатилась — повтор записывается как новое сообщение. Просроченный ключ переиспользуется.
    /// Заодно удаляются просроченные ключи автора (по префиксу первичного ключа), так таблица не растёт.
    /// </summary>
    private static async Task<bool> ClaimMessageRequestAsync(Npgsql.NpgsqlConnection connection,
        Npgsql.NpgsqlTransaction transaction, Guid authorId, string? idempotencyKey, Guid replyId, CancellationToken ct)
    {
        if (idempotencyKey is null) return true;
        var nowUtc = DateTimeOffset.UtcNow;
        var claimed = await connection.ExecuteScalarAsync<Guid?>(new CommandDefinition("""
            DELETE FROM question_message_requests
            WHERE author_id = @AuthorId AND created_at_utc < @CutoffUtc AND idempotency_key <> @Key;

            INSERT INTO question_message_requests (author_id, idempotency_key, reply_id, created_at_utc)
            VALUES (@AuthorId, @Key, @ReplyId, @NowUtc)
            ON CONFLICT (author_id, idempotency_key) DO UPDATE
                SET reply_id = EXCLUDED.reply_id, created_at_utc = EXCLUDED.created_at_utc
                WHERE question_message_requests.created_at_utc < @CutoffUtc
            RETURNING reply_id;
            """, new { AuthorId = authorId, Key = idempotencyKey, ReplyId = replyId, NowUtc = nowUtc, CutoffUtc = nowUtc - MessageRequestRetention },
            transaction, cancellationToken: ct));
        return claimed == replyId;
    }

    public async Task<bool> CloseQuestionByTeacherAsync(
        Guid questionId, Guid teacherId, bool includeAll, CancellationToken ct)
    {
        var affected = await _connection.ExecuteAsync(
            """
            UPDATE questions q
            SET status = @ClosedStatus
            FROM users u
            LEFT JOIN user_groups ug ON ug.user_id = u.id
            WHERE q.id = @QuestionId
              AND q.student_id = u.id
              AND q.status != @ClosedStatus
              AND (
                  @IncludeAll = true
                  OR EXISTS (
                      SELECT 1 FROM teacher_groups tg
                      WHERE tg.teacher_id = @TeacherId AND tg.group_id = ug.group_id
                  )
              );
            """,
            new { QuestionId = questionId, TeacherId = teacherId, IncludeAll = includeAll, ClosedStatus = (int)QuestionStatus.Closed },
            ct);

        return affected > 0;
    }

    public async Task<IReadOnlyCollection<string>> GetLaboratoryTitlesAsync(
        Guid teacherId, bool includeAll, CancellationToken ct)
    {
        var items = await _connection.QueryAsync<string>(
            """
            SELECT DISTINCT q.laboratory_title
            FROM questions q
            JOIN users u ON u.id = q.student_id
            LEFT JOIN user_groups ug ON ug.user_id = u.id
            WHERE q.laboratory_title IS NOT NULL
              AND (
                  @IncludeAll = true
                  OR EXISTS (
                      SELECT 1 FROM teacher_groups tg
                      WHERE tg.teacher_id = @TeacherId AND tg.group_id = ug.group_id
                  )
              )
            ORDER BY q.laboratory_title;
            """,
            new { TeacherId = teacherId, IncludeAll = includeAll },
            ct);

        return items.ToList();
    }

    public async Task<IReadOnlyCollection<Guid>> GetTeacherIdsForStudentAsync(
        Guid studentId, CancellationToken ct)
    {
        var ids = await _connection.QueryAsync<Guid>(
            """
            SELECT DISTINCT tg.teacher_id
            FROM teacher_groups tg
            JOIN user_groups ug ON ug.group_id = tg.group_id
            WHERE ug.user_id = @StudentId;
            """,
            new { StudentId = studentId },
            ct);

        return ids.ToList();
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static async Task<QuestionDetailDto> AttachMessagesAsync(
        Npgsql.NpgsqlConnection connection,
        QuestionDetailDbModel question)
    {
        var messages = await connection.QueryAsync<QuestionReplyDto>(
            """
            SELECT
                r.id AS "Id",
                u.full_name AS "SenderFullName",
                r.is_from_teacher AS "IsFromTeacher",
                r.content AS "Content",
                r.created_at_utc AS "CreatedAtUtc"
            FROM question_replies r
            JOIN users u ON u.id = r.sender_id
            WHERE r.question_id = @QuestionId
            ORDER BY r.created_at_utc ASC;
            """,
            new { QuestionId = question.Id });

        var attachments = (await connection.QueryAsync<QuestionAttachmentDto>("""
            SELECT a.id AS "Id", a.reply_id AS "ReplyId", a.file_name AS "FileName",
                   a.content_type AS "ContentType", a.size_bytes AS "SizeBytes", a.storage_path AS "StoragePath"
            FROM question_attachments a JOIN question_replies r ON r.id = a.reply_id
            WHERE r.question_id = @QuestionId ORDER BY a.id;
            """, new { QuestionId = question.Id })).ToLookup(a => a.ReplyId);

        // Работа и её состояние у автора вопроса: по первичному ключу работы, ux_laboratory_reports_student_id_laboratory_work_id
        // и ix_laboratory_flag_attempts_student_id_laboratory_work_id — одна строка
        var laboratory = question.LaboratoryId is null ? null : await connection.QueryFirstOrDefaultAsync<QuestionLaboratoryDto>("""
            SELECT lw.id AS "Id", lw.title AS "Title", lw.block AS "Block", lw.deadline_at_utc AS "DeadlineAtUtc",
                   lw.has_flag AS "HasFlag",
                   EXISTS (
                       SELECT 1 FROM laboratory_flag_attempts fa
                       WHERE fa.laboratory_work_id = lw.id AND fa.student_id = @StudentId AND fa.is_correct
                   ) AS "FlagSubmitted",
                   r.id AS "ReportId", r.status AS "ReportStatus"
            FROM laboratory_works lw
            LEFT JOIN laboratory_reports r ON r.laboratory_work_id = lw.id AND r.student_id = @StudentId
            WHERE lw.id = @LaboratoryId AND lw.delete_date_utc IS NULL;
            """, new { question.LaboratoryId, question.StudentId });

        return new QuestionDetailDto
        {
            Id = question.Id,
            StudentFullName = question.StudentFullName,
            StudentGroupName = question.StudentGroupName,
            LaboratoryId = question.LaboratoryId,
            LaboratoryTitle = question.LaboratoryTitle,
            Laboratory = laboratory,
            Description = question.Description,
            Status = question.Status,
            CreatedAtUtc = question.CreatedAtUtc,
            Messages = messages.Select(m => m with { Attachments = attachments[m.Id].ToList() }).ToList()
        };
    }

    private static async Task SaveAttachmentsAsync(Npgsql.NpgsqlConnection connection,
        Npgsql.NpgsqlTransaction transaction, Guid replyId,
        IReadOnlyCollection<QuestionAttachmentDto> attachments, CancellationToken ct)
    {
        foreach (var file in attachments)
            await connection.ExecuteAsync(new CommandDefinition("""
                INSERT INTO question_attachments(id, reply_id, file_name, content_type, size_bytes, storage_path)
                VALUES (@Id, @ReplyId, @FileName, @ContentType, @SizeBytes, @StoragePath);
                """, new { file.Id, ReplyId = replyId, file.FileName, file.ContentType, file.SizeBytes, file.StoragePath },
                transaction, cancellationToken: ct));
    }

    private sealed record QuestionDetailDbModel
    {
        public Guid Id { get; init; }
        public string StudentFullName { get; init; } = string.Empty;
        public string? StudentGroupName { get; init; }
        public Guid? LaboratoryId { get; init; }
        public Guid StudentId { get; init; }
        public string? LaboratoryTitle { get; init; }
        public string Description { get; init; } = string.Empty;
        public QuestionStatus Status { get; init; }
        public DateTimeOffset CreatedAtUtc { get; init; }
    }
}
