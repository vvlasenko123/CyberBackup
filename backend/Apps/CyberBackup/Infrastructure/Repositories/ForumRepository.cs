using Application.Abstractions.Services.Forum.Contracts;
using Application.DTO.Forum;
using Application.DTO.Laboratories;
using Dapper;
using Domain.User.Enums;
using Infrastructure.Database.Connection.Contracts;

namespace Infrastructure.Repositories;

/// <summary>
/// Форум на Dapper. Права проверяются в тех же запросах, что читают и меняют данные.
/// Индексы: CreateForum_202612012301 и AddForumTitleSearchIndex_202612012302
/// </summary>
public sealed class ForumRepository : IForumRepository
{
    // Тема видна, если не удалена и не скрыта; скрытую видят модераторы и её автор
    private const string VisibleTopic = """
        t.deleted_at_utc IS NULL
        AND (t.hidden_at_utc IS NULL OR @IsModerator OR t.author_id = @UserId)
        """;

    // Спойлеры темы открыты: тема без работы, пользователь — преподаватель/админ, срок работы прошёл,
    // студент сдал верный флаг (ix_laboratory_flag_attempts_correct_student_work) или отчёт принят
    private const string SpoilersUnlocked = """
        (
            @IsModerator
            OR t.laboratory_work_id IS NULL
            OR lw.deadline_at_utc <= now()
            OR EXISTS (
                SELECT 1 FROM laboratory_flag_attempts fa
                WHERE fa.student_id = @UserId AND fa.laboratory_work_id = t.laboratory_work_id AND fa.is_correct
            )
            OR EXISTS (
                SELECT 1 FROM laboratory_reports lr
                WHERE lr.student_id = @UserId AND lr.laboratory_work_id = t.laboratory_work_id AND lr.status = 4
            )
        )
        """;

    // Поля ответа: текст скрытого ответа видят модераторы и автор, закрытого спойлера — только автор
    private const string ReplyColumns = """
        r.id AS "Id",
        u.full_name AS "AuthorFullName",
        u.role AS "AuthorRole",
        r.author_id = @UserId AS "IsMine",
        CASE
            WHEN r.hidden_at_utc IS NOT NULL AND NOT @IsModerator AND r.author_id <> @UserId THEN NULL
            WHEN r.is_spoiler AND NOT topic.spoilers_unlocked AND r.author_id <> @UserId THEN NULL
            ELSE r.body
        END AS "Body",
        r.is_spoiler AS "IsSpoiler",
        (r.is_spoiler AND NOT topic.spoilers_unlocked AND r.author_id <> @UserId) AS "SpoilerLocked",
        r.hidden_at_utc IS NOT NULL AS "IsHidden",
        r.id IS NOT DISTINCT FROM topic.accepted_reply_id AS "IsAccepted",
        r.created_at_utc AS "CreatedAtUtc"
        """;

    // Лабораторные, к которым можно привязать тему: админ — любые неудалённые, преподаватель — свои,
    // студент — опубликованные и назначенные ему (то же правило, что в списке работ студента)
    private const string LinkableLaboratory = """
        lw.delete_date_utc IS NULL
        AND (
            @IsAdmin
            OR (@IsTeacher AND lw.created_by_teacher_id = @UserId)
            OR (
                @IsStudent
                AND lw.is_published
                AND (NOT lw.restrict_to_groups OR EXISTS (
                    SELECT 1 FROM laboratory_groups lg
                    JOIN user_groups ug ON ug.group_id = lg.group_id
                    WHERE lg.laboratory_work_id = lw.id AND ug.user_id = @UserId
                ))
                AND (lw.restrict_to_groups OR lw.created_by_teacher_id IN (
                    SELECT tg.teacher_id
                    FROM user_groups ug
                    JOIN teacher_groups tg ON tg.group_id = ug.group_id
                    WHERE ug.user_id = @UserId
                ))
            )
        )
        """;

    private const string TopicFilters = $"""
        {VisibleTopic}
        AND (@LaboratoryId IS NULL OR t.laboratory_work_id = @LaboratoryId)
        AND (NOT @Mine OR t.author_id = @UserId)
        AND (@Status = 0 OR (@Status = 1 AND t.accepted_reply_id IS NULL) OR (@Status = 2 AND t.accepted_reply_id IS NOT NULL))
        AND (@TitlePattern IS NULL OR t.title ILIKE @TitlePattern ESCAPE '\')
        """;

    private const string TopicColumns = """
        t.id AS "Id",
        t.title AS "Title",
        left(t.body, 200) AS "Excerpt",
        u.full_name AS "AuthorFullName",
        u.role AS "AuthorRole",
        t.author_id = @UserId AS "IsMine",
        t.laboratory_work_id AS "LaboratoryId",
        lw.title AS "LaboratoryTitle",
        t.accepted_reply_id IS NOT NULL AS "IsSolved",
        t.hidden_at_utc IS NOT NULL AS "IsHidden",
        replies.reply_count AS "ReplyCount",
        t.created_at_utc AS "CreatedAtUtc",
        t.last_activity_at_utc AS "LastActivityAtUtc"
        """;

    // Счётчик ответов без N+1: один LATERAL по ix_forum_replies_topic_created для каждой строки страницы
    private const string ReplyCount = """
        CROSS JOIN LATERAL (
            SELECT COUNT(*)::int AS reply_count
            FROM forum_replies r
            WHERE r.topic_id = t.id AND r.deleted_at_utc IS NULL
        ) replies
        """;

    private readonly IAsyncDbConnection _connection;

    public ForumRepository(IAsyncDbConnection connection)
    {
        _connection = connection;
    }

    /// <inheritdoc />
    public async Task<PagedResultDto<ForumTopicListItemDto>> GetTopicsAsync(
        GetForumTopicsRequest request, string? titlePattern, ForumViewer viewer, CancellationToken cancellationToken)
    {
        const string sql = $"""
            SELECT COUNT(*)::int FROM forum_topics t WHERE {TopicFilters};

            SELECT {TopicColumns}
            FROM forum_topics t
            JOIN users u ON u.id = t.author_id
            LEFT JOIN laboratory_works lw ON lw.id = t.laboratory_work_id
            {ReplyCount}
            WHERE {TopicFilters}
            ORDER BY t.last_activity_at_utc DESC, t.id DESC
            OFFSET @Offset LIMIT @PageSize;
            """;

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        using var grid = await connection.QueryMultipleAsync(new CommandDefinition(sql, new
        {
            viewer.UserId,
            viewer.IsModerator,
            request.LaboratoryId,
            request.Mine,
            Status = (int)request.Status,
            TitlePattern = titlePattern,
            Offset = (request.Page - 1) * request.PageSize,
            request.PageSize
        }, cancellationToken: cancellationToken));

        var total = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<ForumTopicListItemDto>()).ToList();
        return new PagedResultDto<ForumTopicListItemDto>(items, total, request.Page, request.PageSize);
    }

    /// <inheritdoc />
    public async Task<ForumTopicDetailDto?> GetTopicAsync(Guid topicId, ForumViewer viewer, CancellationToken cancellationToken)
    {
        const string sql = $"""
            SELECT {TopicColumns},
                   t.body AS "Body",
                   t.accepted_reply_id AS "AcceptedReplyId",
                   {SpoilersUnlocked} AS "SpoilersUnlocked",
                   (t.hidden_at_utc IS NULL OR @IsModerator) AS "CanReply",
                   (t.author_id = @UserId OR @IsTeacher) AS "CanAccept",
                   @IsModerator AS "CanModerate"
            FROM forum_topics t
            JOIN users u ON u.id = t.author_id
            LEFT JOIN laboratory_works lw ON lw.id = t.laboratory_work_id
            {ReplyCount}
            WHERE t.id = @TopicId AND {VisibleTopic};

            WITH topic AS (
                SELECT t.id, t.accepted_reply_id, {SpoilersUnlocked} AS spoilers_unlocked
                FROM forum_topics t
                LEFT JOIN laboratory_works lw ON lw.id = t.laboratory_work_id
                WHERE t.id = @TopicId AND {VisibleTopic}
            )
            SELECT {ReplyColumns}
            FROM topic
            JOIN forum_replies r ON r.id = topic.accepted_reply_id AND r.topic_id = topic.id
            JOIN users u ON u.id = r.author_id
            WHERE r.deleted_at_utc IS NULL;
            """;

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        using var grid = await connection.QueryMultipleAsync(new CommandDefinition(sql,
            ViewerParameters(viewer, new { TopicId = topicId }), cancellationToken: cancellationToken));

        var topic = await grid.ReadSingleOrDefaultAsync<ForumTopicDetailDto>();
        var accepted = await grid.ReadSingleOrDefaultAsync<ForumReplyDto>();
        return topic is null ? null : topic with { AcceptedReply = accepted };
    }

    /// <inheritdoc />
    public async Task<PagedResultDto<ForumReplyDto>?> GetRepliesAsync(
        Guid topicId, int page, int pageSize, ForumViewer viewer, CancellationToken cancellationToken)
    {
        const string sql = $"""
            SELECT EXISTS (SELECT 1 FROM forum_topics t WHERE t.id = @TopicId AND {VisibleTopic});

            SELECT COUNT(*)::int
            FROM forum_replies r
            JOIN forum_topics t ON t.id = r.topic_id
            WHERE r.topic_id = @TopicId AND r.deleted_at_utc IS NULL AND {VisibleTopic};

            WITH topic AS (
                SELECT t.id, t.accepted_reply_id, {SpoilersUnlocked} AS spoilers_unlocked
                FROM forum_topics t
                LEFT JOIN laboratory_works lw ON lw.id = t.laboratory_work_id
                WHERE t.id = @TopicId AND {VisibleTopic}
            )
            SELECT {ReplyColumns}
            FROM topic
            JOIN forum_replies r ON r.topic_id = topic.id
            JOIN users u ON u.id = r.author_id
            WHERE r.deleted_at_utc IS NULL
            ORDER BY r.created_at_utc, r.id
            OFFSET @Offset LIMIT @PageSize;
            """;

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        using var grid = await connection.QueryMultipleAsync(new CommandDefinition(sql,
            ViewerParameters(viewer, new { TopicId = topicId, Offset = (page - 1) * pageSize, PageSize = pageSize }),
            cancellationToken: cancellationToken));

        if (!await grid.ReadSingleAsync<bool>())
        {
            return null;
        }

        var total = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<ForumReplyDto>()).ToList();
        return new PagedResultDto<ForumReplyDto>(items, total, page, pageSize);
    }

    /// <inheritdoc />
    public async Task<bool> CreateTopicAsync(Guid topicId, CreateForumTopicRequest request, ForumViewer viewer,
        DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        const string sql = $"""
            INSERT INTO forum_topics (id, author_id, laboratory_work_id, title, body, created_at_utc, last_activity_at_utc)
            SELECT @TopicId, @UserId, @LaboratoryId, @Title, @Body, @NowUtc, @NowUtc
            WHERE @LaboratoryId IS NULL
               OR EXISTS (SELECT 1 FROM laboratory_works lw WHERE lw.id = @LaboratoryId AND {LinkableLaboratory})
            """;

        var affected = await _connection.ExecuteAsync(sql, ViewerParameters(viewer, new
        {
            TopicId = topicId,
            request.LaboratoryId,
            request.Title,
            request.Body,
            NowUtc = nowUtc
        }), cancellationToken);

        return affected > 0;
    }

    /// <inheritdoc />
    public async Task<ForumReplyCreateResult> CreateReplyAsync(Guid topicId, Guid replyId, CreateForumReplyRequest request,
        ForumViewer viewer, ForumNotificationText notification, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        // Один запрос: тема доступна для ответа → ответ → активность темы → уведомление автору темы
        const string sql = """
            WITH topic AS (
                SELECT t.id, t.author_id, t.title
                FROM forum_topics t
                WHERE t.id = @TopicId AND t.deleted_at_utc IS NULL AND (t.hidden_at_utc IS NULL OR @IsModerator)
            ),
            inserted AS (
                INSERT INTO forum_replies (id, topic_id, author_id, body, is_spoiler, created_at_utc)
                SELECT @ReplyId, topic.id, @UserId, @Body, @IsSpoiler, @NowUtc FROM topic
                RETURNING topic_id
            ),
            touched AS (
                UPDATE forum_topics t SET last_activity_at_utc = @NowUtc
                FROM inserted WHERE t.id = inserted.topic_id
                RETURNING t.id
            ),
            notified AS (
                INSERT INTO notifications (id, user_id, calendar_event_id, title, message, is_read, created_at_utc)
                SELECT @NotificationId, topic.author_id, NULL, @NotificationTitle,
                       replace(@NotificationTemplate, '{0}', left(topic.title, 150)), FALSE, @NowUtc
                FROM topic JOIN inserted ON inserted.topic_id = topic.id
                WHERE topic.author_id <> @UserId
                RETURNING id, user_id, message
            )
            SELECT EXISTS (SELECT 1 FROM inserted) AS "Created",
                   (SELECT id FROM notified) AS "NotificationId",
                   (SELECT user_id FROM notified) AS "NotifiedUserId",
                   (SELECT message FROM notified) AS "NotificationMessage",
                   (SELECT COUNT(*) FROM touched) AS "Touched"
            """;

        var row = await _connection.QueryFirstOrDefaultAsync<ReplyCreateRow>(sql, ViewerParameters(viewer, new
        {
            TopicId = topicId,
            ReplyId = replyId,
            request.Body,
            request.IsSpoiler,
            NowUtc = nowUtc,
            NotificationId = UUIDNext.Uuid.NewSequential(),
            NotificationTitle = notification.Title,
            NotificationTemplate = notification.MessageTemplate
        }), cancellationToken);

        return row is null
            ? new ForumReplyCreateResult(false, null, null, null)
            : new ForumReplyCreateResult(row.Created, row.NotificationId, row.NotifiedUserId, row.NotificationMessage);
    }

    /// <inheritdoc />
    public async Task<ForumAcceptResult> AcceptReplyAsync(Guid topicId, Guid? replyId, ForumViewer viewer,
        ForumNotificationText topicAuthorNotification, ForumNotificationText replyAuthorNotification,
        DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        // Отмечают автор темы и преподаватель; уведомления — только при смене решения на новый ответ
        const string sql = $"""
            WITH topic AS (
                SELECT t.id, t.author_id, t.title, t.accepted_reply_id
                FROM forum_topics t
                WHERE t.id = @TopicId AND {VisibleTopic}
            ),
            allowed AS (
                SELECT topic.* FROM topic WHERE topic.author_id = @UserId OR @IsTeacher
            ),
            reply AS (
                SELECT r.id, r.author_id
                FROM forum_replies r JOIN allowed ON r.topic_id = allowed.id
                WHERE r.id = @ReplyId AND r.deleted_at_utc IS NULL AND r.hidden_at_utc IS NULL
            ),
            updated AS (
                UPDATE forum_topics t
                SET accepted_reply_id = @ReplyId,
                    accepted_by_id = CASE WHEN @ReplyId IS NULL THEN NULL ELSE @UserId END
                FROM allowed
                WHERE t.id = allowed.id AND (@ReplyId IS NULL OR EXISTS (SELECT 1 FROM reply))
                RETURNING t.id
            ),
            recipients AS (
                SELECT allowed.author_id AS user_id, @TopicAuthorTitle AS title,
                       replace(@TopicAuthorTemplate, '{"{0}"}', left(allowed.title, 150)) AS message
                FROM allowed JOIN reply ON TRUE
                WHERE allowed.accepted_reply_id IS DISTINCT FROM reply.id AND allowed.author_id <> @UserId
                UNION ALL
                SELECT reply.author_id, @ReplyAuthorTitle,
                       replace(@ReplyAuthorTemplate, '{"{0}"}', left(allowed.title, 150))
                FROM allowed JOIN reply ON TRUE
                WHERE allowed.accepted_reply_id IS DISTINCT FROM reply.id
                  AND reply.author_id <> @UserId AND reply.author_id <> allowed.author_id
            ),
            notified AS (
                INSERT INTO notifications (id, user_id, calendar_event_id, title, message, is_read, created_at_utc)
                SELECT gen_random_uuid(), recipients.user_id, NULL, recipients.title, recipients.message, FALSE, @NowUtc
                FROM recipients
                WHERE EXISTS (SELECT 1 FROM updated)
                RETURNING id, user_id, title, message
            )
            SELECT EXISTS (SELECT 1 FROM topic) AS "TopicFound",
                   EXISTS (SELECT 1 FROM allowed) AS "Allowed",
                   EXISTS (SELECT 1 FROM updated) AS "Updated",
                   COALESCE((SELECT json_agg(json_build_object(
                       'notificationId', id, 'userId', user_id, 'title', title, 'message', message))::text FROM notified), '[]')
                       AS "NotificationsJson"
            """;

        var row = await _connection.QueryFirstOrDefaultAsync<AcceptRow>(sql, ViewerParameters(viewer, new
        {
            TopicId = topicId,
            ReplyId = replyId,
            NowUtc = nowUtc,
            TopicAuthorTitle = topicAuthorNotification.Title,
            TopicAuthorTemplate = topicAuthorNotification.MessageTemplate,
            ReplyAuthorTitle = replyAuthorNotification.Title,
            ReplyAuthorTemplate = replyAuthorNotification.MessageTemplate
        }), cancellationToken);

        if (row is null)
        {
            return new ForumAcceptResult(false, false, false, []);
        }

        var notifications = System.Text.Json.JsonSerializer.Deserialize<List<ForumNotificationRecipient>>(
            row.NotificationsJson, JsonOptions) ?? [];
        return new ForumAcceptResult(row.TopicFound, row.Allowed, row.Updated, notifications);
    }

    /// <inheritdoc />
    public async Task<bool> SetTopicHiddenAsync(Guid topicId, bool hidden, ForumViewer viewer, DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE forum_topics
            SET hidden_at_utc = CASE WHEN @Hidden THEN COALESCE(hidden_at_utc, @NowUtc) END,
                hidden_by_id = CASE WHEN @Hidden THEN COALESCE(hidden_by_id, @UserId) END
            WHERE id = @TopicId AND deleted_at_utc IS NULL AND @IsModerator
            """;

        return await _connection.ExecuteAsync(sql,
            ViewerParameters(viewer, new { TopicId = topicId, Hidden = hidden, NowUtc = nowUtc }), cancellationToken) > 0;
    }

    /// <inheritdoc />
    public async Task<bool> DeleteTopicAsync(Guid topicId, ForumViewer viewer, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE forum_topics
            SET deleted_at_utc = @NowUtc, deleted_by_id = @UserId
            WHERE id = @TopicId AND deleted_at_utc IS NULL AND @IsModerator
            """;

        return await _connection.ExecuteAsync(sql,
            ViewerParameters(viewer, new { TopicId = topicId, NowUtc = nowUtc }), cancellationToken) > 0;
    }

    /// <inheritdoc />
    public async Task<bool> SetReplyHiddenAsync(Guid replyId, bool hidden, ForumViewer viewer, DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        const string sql = """
            WITH changed AS (
                UPDATE forum_replies r
                SET hidden_at_utc = CASE WHEN @Hidden THEN COALESCE(r.hidden_at_utc, @NowUtc) END,
                    hidden_by_id = CASE WHEN @Hidden THEN COALESCE(r.hidden_by_id, @UserId) END
                FROM forum_topics t
                WHERE r.id = @ReplyId AND r.deleted_at_utc IS NULL
                  AND t.id = r.topic_id AND t.deleted_at_utc IS NULL AND @IsModerator
                RETURNING r.id, r.topic_id
            ),
            unaccepted AS (
                UPDATE forum_topics t SET accepted_reply_id = NULL, accepted_by_id = NULL
                FROM changed
                WHERE @Hidden AND t.id = changed.topic_id AND t.accepted_reply_id = changed.id
                RETURNING t.id
            )
            SELECT COUNT(*)::int FROM changed
            """;

        return await _connection.QueryFirstOrDefaultAsync<int>(sql,
            ViewerParameters(viewer, new { ReplyId = replyId, Hidden = hidden, NowUtc = nowUtc }), cancellationToken) > 0;
    }

    /// <inheritdoc />
    public async Task<bool> DeleteReplyAsync(Guid replyId, ForumViewer viewer, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        const string sql = """
            WITH changed AS (
                UPDATE forum_replies r
                SET deleted_at_utc = @NowUtc, deleted_by_id = @UserId
                FROM forum_topics t
                WHERE r.id = @ReplyId AND r.deleted_at_utc IS NULL
                  AND t.id = r.topic_id AND t.deleted_at_utc IS NULL AND @IsModerator
                RETURNING r.id, r.topic_id
            ),
            unaccepted AS (
                UPDATE forum_topics t SET accepted_reply_id = NULL, accepted_by_id = NULL
                FROM changed
                WHERE t.id = changed.topic_id AND t.accepted_reply_id = changed.id
                RETURNING t.id
            )
            SELECT COUNT(*)::int FROM changed
            """;

        return await _connection.QueryFirstOrDefaultAsync<int>(sql,
            ViewerParameters(viewer, new { ReplyId = replyId, NowUtc = nowUtc }), cancellationToken) > 0;
    }

    /// <inheritdoc />
    public Task<IReadOnlyCollection<ForumLaboratoryOptionDto>> GetLaboratoryOptionsAsync(ForumViewer viewer,
        CancellationToken cancellationToken)
    {
        const string sql = $"""
            SELECT lw.id AS "Id", lw.title AS "Title"
            FROM laboratory_works lw
            WHERE {LinkableLaboratory}
            ORDER BY lw.title, lw.id
            LIMIT 500
            """;

        return _connection.QueryAsync<ForumLaboratoryOptionDto>(sql, ViewerParameters(viewer, null), cancellationToken);
    }

    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new(System.Text.Json.JsonSerializerDefaults.Web);

    // Роль и пользователь — в каждом запросе одинаково, плюс параметры конкретного запроса
    private static DynamicParameters ViewerParameters(ForumViewer viewer, object? extra)
    {
        var parameters = new DynamicParameters(extra);
        parameters.Add("UserId", viewer.UserId);
        parameters.Add("IsModerator", viewer.IsModerator);
        parameters.Add("IsTeacher", viewer.IsTeacher);
        parameters.Add("IsAdmin", viewer.IsAdmin);
        parameters.Add("IsStudent", viewer.IsStudent);
        return parameters;
    }

    private sealed class ReplyCreateRow
    {
        public bool Created { get; init; }
        public Guid? NotificationId { get; init; }
        public Guid? NotifiedUserId { get; init; }
        public string? NotificationMessage { get; init; }
        public long Touched { get; init; }
    }

    private sealed class AcceptRow
    {
        public bool TopicFound { get; init; }
        public bool Allowed { get; init; }
        public bool Updated { get; init; }
        public string NotificationsJson { get; init; } = "[]";
    }
}
