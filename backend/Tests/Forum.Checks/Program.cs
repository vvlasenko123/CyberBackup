using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Forum;
using Application.DTO.Auth;
using Application.DTO.Calendar;
using Application.DTO.Forum;
using Application.DTO.Posts;
using Dapper;
using Domain.User.Enums;
using Infrastructure;
using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Migrations.Contracts;
using Infrastructure.Exceptions;
using Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

// CB-17: форум и лента на настоящем PostgreSQL. Схема создаётся всеми миграциями проекта в отдельной схеме,
// проверки идут через настоящие ForumService/ForumRepository/PostRepository: права в SQL, спойлеры,
// модерация, уведомления, пагинация, поиск и планы запросов по индексам
var connectionString = Environment.GetEnvironmentVariable("CYBERBACKUP_TEST_POSTGRES")
    ?? throw new InvalidOperationException("Set CYBERBACKUP_TEST_POSTGRES to a test PostgreSQL connection string.");
var schema = "forum_checks_" + Guid.NewGuid().ToString("N");
await using var admin = new NpgsqlConnection(connectionString);
await admin.OpenAsync();
await admin.ExecuteAsync($"CREATE SCHEMA {schema}");
try
{
    var db = new TestConnection(new NpgsqlConnectionStringBuilder(connectionString) { SearchPath = schema }.ConnectionString);
    var services = new ServiceCollection();
    services.AddSingleton<IAsyncDbConnection>(db);
    services.AddInfrastructure();
    await using var provider = services.BuildServiceProvider();
    var migrations = provider.GetServices<IDatabaseMigration>()
        .OrderBy(x => long.Parse(x.Id[(x.Id.LastIndexOf('_') + 1)..]))
        .ToList();
    foreach (var migration in migrations)
        await migration.MigrateUp(default);

    // Миграции откатываются и повторяются без ошибок
    var forumMigration = migrations.Single(x => x.Id == "CreateForum_202612012301");
    var searchMigration = migrations.Single(x => x.Id == "AddForumTitleSearchIndex_202612012302");
    await searchMigration.MigrateDown(default);
    await forumMigration.MigrateDown(default);
    Check(!await Exists("SELECT 1 FROM pg_tables WHERE schemaname = current_schema() AND tablename = 'forum_topics'"),
        "forum migration rolls back");
    await forumMigration.MigrateUp(default);
    await forumMigration.MigrateUp(default);
    await searchMigration.MigrateUp(default);
    await searchMigration.MigrateUp(default);
    foreach (var index in new[] { "ix_forum_topics_activity", "ix_forum_topics_author_activity", "ix_forum_topics_laboratory_activity",
                 "ix_forum_replies_topic_created", "ix_forum_replies_author_id", "ix_forum_topics_accepted_reply_id",
                 "ix_forum_topics_title_trgm" })
        Check(await Exists($"SELECT 1 FROM pg_indexes WHERE schemaname = current_schema() AND indexname = '{index}'"),
            $"index {index} exists after re-running migrations");
    Check(await Exists("SELECT 1 FROM pg_extension WHERE extname = 'pg_trgm'"), "pg_trgm is available in postgres:16-alpine");

    // Пользователи, группа, работы
    var studentA = await CreateUser("a@example.com", UserRole.Student);
    var studentB = await CreateUser("b@example.com", UserRole.Student);
    var outsider = await CreateUser("c@example.com", UserRole.Student);
    var teacher = await CreateUser("t@example.com", UserRole.Teacher);
    var otherTeacher = await CreateUser("t2@example.com", UserRole.Teacher);
    var adminUser = await CreateUser("admin@example.com", UserRole.Admin);
    var group = Guid.NewGuid();
    await db.ExecuteAsync("INSERT INTO groups (id, name, created_at) VALUES (@G, 'КБ-01', now())", new { G = group }, default);
    foreach (var member in new[] { studentA, studentB, teacher })
        await db.ExecuteAsync("INSERT INTO user_groups (user_id, group_id) VALUES (@U, @G)", new { U = member, G = group }, default);
    await db.ExecuteAsync("INSERT INTO teacher_groups (teacher_id, group_id, added_at_utc) VALUES (@T, @G, now())",
        new { T = teacher, G = group }, default);
    var labOpen = await CreateLab("SQL-инъекции", teacher, DateTimeOffset.UtcNow.AddDays(7));
    var labForeign = await CreateLab("Чужая работа", otherTeacher, DateTimeOffset.UtcNow.AddDays(7));
    var labPast = await CreateLab("XSS", teacher, DateTimeOffset.UtcNow.AddDays(-1));

    var push = new RecordingPush();
    var user = new SwitchableUser();
    var repository = new ForumRepository(db);
    var forum = new ForumService(repository, user, push, TimeProvider.System, NullLogger<ForumService>.Instance);
    ForumService As(Guid id, UserRole role) { user.Set(id, role); return forum; }

    // Привязка к лабораторной: только к доступной (IDOR)
    var studentLabs = (await As(studentA, UserRole.Student).GetLaboratoryOptionsAsync(default)).Select(x => x.Id).ToHashSet();
    Check(studentLabs.SetEquals([labOpen, labPast]), "student links only assigned laboratories");
    Check((await As(outsider, UserRole.Student).GetLaboratoryOptionsAsync(default)).Count == 0, "student without a group links none");
    Check((await As(otherTeacher, UserRole.Teacher).GetLaboratoryOptionsAsync(default)).Select(x => x.Id).SequenceEqual([labForeign]),
        "teacher links own laboratories");
    Check((await As(adminUser, UserRole.Admin).GetLaboratoryOptionsAsync(default)).Count == 3, "admin links any laboratory");
    await ExpectCode(ErrorCodes.ForumLaboratoryInvalid, () => As(studentA, UserRole.Student).CreateTopicAsync(
        new CreateForumTopicRequest { Title = "Вопрос", Body = "Текст", LaboratoryId = labForeign }, default));
    Check(await Count("SELECT COUNT(*) FROM forum_topics") == 0, "refused topic is not stored");

    var topic1 = (await As(studentA, UserRole.Student).CreateTopicAsync(
        new CreateForumTopicRequest { Title = "Не работает UNION", Body = "Что не так?", LaboratoryId = labOpen }, default)).Id;
    var topic2 = (await forum.CreateTopicAsync(
        new CreateForumTopicRequest { Title = "Поиск 100% совпадения", Body = "Как искать?" }, default)).Id;
    var topic3 = (await As(teacher, UserRole.Teacher).CreateTopicAsync(
        new CreateForumTopicRequest { Title = "Разбор XSS", Body = "Обсуждаем после срока", LaboratoryId = labPast }, default)).Id;

    // Ответ создаёт уведомление автору темы в том же запросе; свой ответ — без уведомления
    var spoiler = (await As(studentB, UserRole.Student).CreateReplyAsync(topic1,
        new CreateForumReplyRequest { Body = "Готовый флаг: NEO{union_select}" }, default)).Id;
    Check(await Count("SELECT COUNT(*) FROM notifications WHERE user_id = @U", new { U = studentA }) == 1,
        "topic author is notified about a reply");
    Check(push.Sent.Single().UserId == studentA && push.Sent.Single().Message.Message.Contains("Не работает UNION"),
        "reply notification is pushed with the topic title");
    var own = (await As(studentA, UserRole.Student).CreateReplyAsync(topic1,
        new CreateForumReplyRequest { Body = "Спасибо, попробую" }, default)).Id;
    Check(await Count("SELECT COUNT(*) FROM notifications WHERE user_id = @U", new { U = studentA }) == 1,
        "own reply does not notify the author");
    Check(await Exists("SELECT 1 FROM forum_replies WHERE id = @R AND is_spoiler", new { R = spoiler }),
        "flag-like reply is stored as a spoiler");

    // Спойлеры: закрыты до сдачи флага или срока, автору и преподавателю видны
    async Task<ForumReplyDto> SpoilerAs(Guid id, UserRole role) =>
        (await As(id, role).GetRepliesAsync(topic1, 1, 20, default)).Items.Single(x => x.Id == spoiler);
    var locked = await SpoilerAs(outsider, UserRole.Student);
    Check(locked is { Body: null, SpoilerLocked: true, IsSpoiler: true }, "spoiler is locked for a student who has not solved the lab");
    Check((await SpoilerAs(studentA, UserRole.Student)).Body is null, "topic author also waits for the flag");
    Check((await SpoilerAs(studentB, UserRole.Student)).Body is not null, "spoiler author sees own text");
    Check((await SpoilerAs(teacher, UserRole.Teacher)).Body is not null, "teacher sees spoilers");
    await db.ExecuteAsync("""
        INSERT INTO laboratory_flag_attempts (id, student_id, laboratory_work_id, submitted_flag_hash, submitted_flag_masked, is_correct, create_date_utc)
        VALUES (@Id, @S, @L, 'h', 'NEO{***}', true, now())
        """, new { Id = Guid.NewGuid(), S = studentA, L = labOpen }, default);
    Check((await SpoilerAs(studentA, UserRole.Student)) is { SpoilerLocked: false, Body: not null }, "spoiler opens after the right flag");
    Check((await As(studentA, UserRole.Student).GetTopicAsync(topic1, default)).SpoilersUnlocked, "topic reports unlocked spoilers");
    await As(teacher, UserRole.Teacher).CreateReplyAsync(topic3, new CreateForumReplyRequest { Body = "Решение", IsSpoiler = true }, default);
    var afterDeadline = (await As(outsider, UserRole.Student).GetRepliesAsync(topic3, 1, 20, default)).Items.Single();
    Check(afterDeadline is { SpoilerLocked: false, Body: "Решение" }, "spoilers open after the deadline");

    // Принятый ответ: автор темы и преподаватель; чужой студент и админ — нет
    await ExpectCode(ErrorCodes.ForumAcceptForbidden, () => As(studentB, UserRole.Student).AcceptReplyAsync(topic1,
        new AcceptForumReplyRequest { ReplyId = spoiler }, default));
    await ExpectCode(ErrorCodes.ForumAcceptForbidden, () => As(adminUser, UserRole.Admin).AcceptReplyAsync(topic1,
        new AcceptForumReplyRequest { ReplyId = spoiler }, default));
    var foreignReply = (await As(studentB, UserRole.Student).CreateReplyAsync(topic2,
        new CreateForumReplyRequest { Body = "Через ILIKE" }, default)).Id;
    await ExpectCode(ErrorCodes.ForumReplyNotFound, () => As(studentA, UserRole.Student).AcceptReplyAsync(topic1,
        new AcceptForumReplyRequest { ReplyId = foreignReply }, default));
    var beforeAccept = await Count("SELECT COUNT(*) FROM notifications");
    await As(studentA, UserRole.Student).AcceptReplyAsync(topic1, new AcceptForumReplyRequest { ReplyId = spoiler }, default);
    Check(await Count("SELECT COUNT(*) FROM notifications") == beforeAccept + 1
          && await Exists("SELECT 1 FROM notifications WHERE user_id = @U AND title = 'Ваш ответ — решение'", new { U = studentB }),
        "author's accept notifies only the reply author");
    await As(studentA, UserRole.Student).AcceptReplyAsync(topic1, new AcceptForumReplyRequest { ReplyId = spoiler }, default);
    Check(await Count("SELECT COUNT(*) FROM notifications") == beforeAccept + 1, "re-accepting the same reply does not notify again");
    await As(teacher, UserRole.Teacher).AcceptReplyAsync(topic1, new AcceptForumReplyRequest { ReplyId = own }, default);
    Check(await Exists("SELECT 1 FROM notifications WHERE user_id = @U AND title = 'Выбрано решение'", new { U = studentA })
          && await Count("SELECT COUNT(*) FROM notifications") == beforeAccept + 2,
        "teacher's accept notifies the topic author once even when they wrote the reply");
    var detail = await As(outsider, UserRole.Student).GetTopicAsync(topic1, default);
    Check(detail is { IsSolved: true, CanAccept: false, CanModerate: false } && detail.AcceptedReply?.Id == own,
        "everyone sees the accepted reply");

    // Модерация: права в SQL, скрытое видят модераторы и автор
    Check(!await repository.SetTopicHiddenAsync(topic1, true, new ForumViewer(studentA, UserRole.Student), DateTimeOffset.UtcNow, default),
        "SQL refuses hiding by a student even without the role check above it");
    await As(teacher, UserRole.Teacher).SetTopicHiddenAsync(topic1, new SetForumHiddenRequest { Hidden = true }, default);
    await ExpectCode(ErrorCodes.ForumTopicNotFound, () => As(outsider, UserRole.Student).GetTopicAsync(topic1, default));
    await ExpectCode(ErrorCodes.ForumTopicNotFound, () => As(outsider, UserRole.Student).GetRepliesAsync(topic1, 1, 20, default));
    Check((await As(outsider, UserRole.Student).GetTopicsAsync(new GetForumTopicsRequest(), default)).Items.All(x => x.Id != topic1),
        "hidden topic is not listed for others");
    var authorView = await As(studentA, UserRole.Student).GetTopicAsync(topic1, default);
    Check(authorView is { IsHidden: true, CanReply: false }, "author sees own hidden topic but cannot reply");
    await ExpectCode(ErrorCodes.ForumTopicNotFound, () => As(studentA, UserRole.Student).CreateReplyAsync(topic1,
        new CreateForumReplyRequest { Body = "Ответ" }, default));
    Check((await As(adminUser, UserRole.Admin).GetTopicsAsync(new GetForumTopicsRequest(), default)).Items.Any(x => x.Id == topic1 && x.IsHidden),
        "moderators see hidden topics");
    await As(adminUser, UserRole.Admin).SetTopicHiddenAsync(topic1, new SetForumHiddenRequest { Hidden = false }, default);

    await As(teacher, UserRole.Teacher).SetReplyHiddenAsync(own, new SetForumHiddenRequest { Hidden = true }, default);
    var hiddenReply = (await As(outsider, UserRole.Student).GetRepliesAsync(topic1, 1, 20, default)).Items.Single(x => x.Id == own);
    Check(hiddenReply is { IsHidden: true, Body: null }, "hidden reply is a placeholder for others");
    Check((await As(studentA, UserRole.Student).GetRepliesAsync(topic1, 1, 20, default)).Items.Single(x => x.Id == own).Body is not null,
        "hidden reply's author still sees the text");
    Check(!(await forum.GetTopicAsync(topic1, default)).IsSolved, "hiding the accepted reply clears the solution");

    await As(teacher, UserRole.Teacher).DeleteReplyAsync(spoiler, default);
    Check((await forum.GetRepliesAsync(topic1, 1, 20, default)).Items.All(x => x.Id != spoiler), "deleted reply disappears");
    Check(await Exists("SELECT 1 FROM forum_replies WHERE id = @R AND deleted_at_utc IS NOT NULL AND deleted_by_id = @T",
        new { R = spoiler, T = teacher }), "deleted reply is kept for audit with the moderator id");
    await ExpectCode(ErrorCodes.ForumReplyNotFound, () => forum.DeleteReplyAsync(spoiler, default));
    var listed = (await forum.GetTopicsAsync(new GetForumTopicsRequest(), default)).Items.Single(x => x.Id == topic1);
    Check(listed.ReplyCount == 1, $"reply count skips deleted replies and keeps hidden ones (got {listed.ReplyCount})");

    // Поиск, фильтры, пагинация
    async Task<IReadOnlyCollection<ForumTopicListItemDto>> Find(GetForumTopicsRequest request) =>
        (await As(outsider, UserRole.Student).GetTopicsAsync(request, default)).Items;
    Check((await Find(new GetForumTopicsRequest { Search = "100%" })).Select(x => x.Id).SequenceEqual([topic2]),
        "search escapes % and finds the literal title");
    Check((await Find(new GetForumTopicsRequest { Search = "пОиСк" })).Count == 1, "search ignores case");
    Check((await Find(new GetForumTopicsRequest { Search = "_" })).Count == 0, "underscore is not a wildcard");
    Check((await Find(new GetForumTopicsRequest { LaboratoryId = labPast })).Select(x => x.Id).SequenceEqual([topic3]), "laboratory filter");
    Check((await As(studentA, UserRole.Student).GetTopicsAsync(new GetForumTopicsRequest { Mine = true }, default)).Items
        .Select(x => x.Id).ToHashSet().SetEquals([topic1, topic2]), "mine filter");
    await As(teacher, UserRole.Teacher).AcceptReplyAsync(topic3,
        new AcceptForumReplyRequest { ReplyId = afterDeadline.Id }, default);
    Check((await Find(new GetForumTopicsRequest { Status = ForumTopicStatusFilter.Solved })).Select(x => x.Id).SequenceEqual([topic3]),
        "solved filter");
    Check((await Find(new GetForumTopicsRequest { Status = ForumTopicStatusFilter.Open })).All(x => x.Id != topic3), "open filter");

    await As(teacher, UserRole.Teacher).DeleteTopicAsync(topic2, default);
    await ExpectCode(ErrorCodes.ForumTopicNotFound, () => As(adminUser, UserRole.Admin).GetTopicAsync(topic2, default));
    Check(await Exists("SELECT 1 FROM forum_topics WHERE id = @T AND deleted_at_utc IS NOT NULL", new { T = topic2 }),
        "deleted topic is kept for audit");

    for (var i = 0; i < 23; i++)
        await As(studentB, UserRole.Student).CreateTopicAsync(new CreateForumTopicRequest { Title = $"Тема номер {i:00}", Body = "Текст" }, default);
    var page1 = await As(outsider, UserRole.Student).GetTopicsAsync(new GetForumTopicsRequest { PageSize = 10 }, default);
    var page3 = await forum.GetTopicsAsync(new GetForumTopicsRequest { PageSize = 10, Page = 3 }, default);
    Check(page1.TotalCount == 25 && page1.Items.Count == 10 && page3.Items.Count == 5, $"topics are paged (total {page1.TotalCount})");
    Check(page1.Items.First().Title == "Тема номер 22", "latest activity first");
    var allIds = new List<Guid>();
    for (var p = 1; p <= 3; p++)
        allIds.AddRange((await forum.GetTopicsAsync(new GetForumTopicsRequest { PageSize = 10, Page = p }, default)).Items.Select(x => x.Id));
    Check(allIds.Distinct().Count() == 25, "pages do not overlap or skip topics");

    // Лента: право удалить считается тем же правилом, что и DELETE
    var posts = new PostRepository(db);
    await db.ExecuteAsync("""
        INSERT INTO posts (id, author_id, title, content, category, created_at_utc)
        VALUES (@P1, @T, 'Своё', 'x', 2, now()), (@P2, @A, 'Админское', 'x', 2, now())
        """, new { P1 = Guid.NewGuid(), P2 = Guid.NewGuid(), T = teacher, A = adminUser }, default);
    var teacherFeed = await posts.GetPostsAsync(new GetPostsRequest(), teacher, false, false, default);
    Check(teacherFeed.Items.Single(x => x.Title == "Своё").CanDelete && !teacherFeed.Items.Single(x => x.Title == "Админское").CanDelete,
        "teacher may delete only own posts");
    Check((await posts.GetPostsAsync(new GetPostsRequest(), adminUser, false, true, default)).Items.All(x => x.CanDelete),
        "admin may delete every post");

    // Планы: каждая выборка форума обслуживается своим индексом (статистика — как после autovacuum)
    // Объём, при котором планировщик выбирает индексы честно, а не из-за крошечной таблицы
    await db.ExecuteAsync("""
        INSERT INTO forum_topics (id, author_id, title, body, created_at_utc, last_activity_at_utc)
        SELECT gen_random_uuid(), @A, 'Тема ' || md5(g::text), 'Текст', now() - g * interval '1 minute', now() - g * interval '1 minute'
        FROM generate_series(1, 5000) g;
        INSERT INTO forum_replies (id, topic_id, author_id, body, created_at_utc)
        SELECT gen_random_uuid(), t.id, @A, 'Ответ', now()
        FROM forum_topics t CROSS JOIN generate_series(1, 3)
        WHERE t.title LIKE 'Тема %';
        ANALYZE forum_topics, forum_replies;
        """, new { A = otherTeacher }, default);
    await Plan("ix_forum_topics_activity", """
        SELECT t.id FROM forum_topics t WHERE t.deleted_at_utc IS NULL AND t.hidden_at_utc IS NULL
        ORDER BY t.last_activity_at_utc DESC, t.id DESC LIMIT 20
        """, null);
    await Plan("ix_forum_topics_author_activity", """
        SELECT t.id FROM forum_topics t WHERE t.deleted_at_utc IS NULL AND t.author_id = @U
        ORDER BY t.last_activity_at_utc DESC, t.id DESC LIMIT 20
        """, new { U = studentA });
    await Plan("ix_forum_topics_laboratory_activity", """
        SELECT t.id FROM forum_topics t WHERE t.deleted_at_utc IS NULL AND t.laboratory_work_id = @L
        ORDER BY t.last_activity_at_utc DESC, t.id DESC LIMIT 20
        """, new { L = labOpen });
    // Значение шаблона подставлено литералом: EXPLAIN через расширенный протокол планирует параметр как неизвестный,
    // а запрос репозитория (безымянный оператор) планируется с привязанным значением, как здесь
    await Plan("ix_forum_topics_title_trgm", """
        SELECT t.id FROM forum_topics t WHERE t.deleted_at_utc IS NULL AND t.title ILIKE '%номер 07%' ESCAPE '\'
        """, null, "SET enable_indexscan = off");
    await Plan("ix_forum_replies_topic_created", """
        SELECT r.id FROM forum_replies r WHERE r.topic_id = @T AND r.deleted_at_utc IS NULL
        ORDER BY r.created_at_utc, r.id LIMIT 20
        """, new { T = topic1 });
    await Plan("ix_forum_replies_topic_created", """
        SELECT COUNT(*) FROM forum_replies r WHERE r.topic_id = @T AND r.deleted_at_utc IS NULL
        """, new { T = topic1 });

    Console.WriteLine("Passed: forum — migrations up/down, lab linking IDOR, notifications, spoilers, accepted reply rights, moderation and audit, search/filters/paging, feed delete right, index plans.");

    async Task Plan(string index, string sql, object? param, string? extraSetting = null)
    {
        await using var connection = await db.CreateConnectionAsync(default);
        await connection.ExecuteAsync("SET enable_seqscan = off");
        if (extraSetting is not null)
            await connection.ExecuteAsync(extraSetting);
        var plan = string.Join('\n', await connection.QueryAsync<string>("EXPLAIN " + sql, param));
        var definition = await connection.QueryFirstOrDefaultAsync<string>(
            "SELECT indexdef FROM pg_indexes WHERE schemaname = current_schema() AND indexname = @I", new { I = index });
        Check(plan.Contains(index), $"plan uses {index} ({definition}):\n{plan}");
    }

    async Task<bool> Exists(string sql, object? param = null) =>
        await db.QueryFirstOrDefaultAsync<bool>($"SELECT EXISTS ({sql})", param, default);

    async Task<long> Count(string sql, object? param = null) => await db.QueryFirstOrDefaultAsync<long>(sql, param, default);

    async Task<Guid> CreateUser(string email, UserRole role)
    {
        var id = Guid.NewGuid();
        await db.ExecuteAsync("""
            INSERT INTO users (id, email, password, full_name, role, is_active, must_change_password, created_at, updated_at)
            VALUES (@Id, @Email, 'hash', @Email, @Role, true, false, now(), now())
            """, new { Id = id, Email = email, Role = (int)role }, default);
        return id;
    }

    async Task<Guid> CreateLab(string title, Guid author, DateTimeOffset deadline)
    {
        var id = Guid.NewGuid();
        await db.ExecuteAsync("""
            INSERT INTO laboratory_works (id, title, short_description, description, narrative, goal, difficulty, block,
                max_points, has_flag, expected_flag_hash, is_published, sort_order, create_date_utc, created_by_teacher_id, deadline_at_utc)
            VALUES (@Id, @Title, '', 'Описание', '', '', 1, 'Блок', 10, true, 'hash', true, 1, now(), @Author, @Deadline)
            """, new { Id = id, Title = title, Author = author, Deadline = deadline }, default);
        return id;
    }
}
finally
{
    NpgsqlConnection.ClearAllPools();
    await admin.ExecuteAsync($"DROP SCHEMA {schema} CASCADE");
}

static async Task ExpectCode(string code, Func<Task> action)
{
    try
    {
        await action();
    }
    catch (BusinessException error) when (error.Code == code)
    {
        return;
    }

    throw new InvalidOperationException($"Failed: expected {code}");
}

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("Failed: " + message);
}

sealed class SwitchableUser : IJwtService
{
    private CurrentTokenUserDto _user = new(Guid.Empty, UserRole.Student);

    public void Set(Guid id, UserRole role) => _user = new CurrentTokenUserDto(id, role);

    public GeneratedAccessTokenDto GenerateAccessToken(TokenUserDataDto userData) => throw new NotSupportedException();

    public CurrentTokenUserDto GetCurrentUser() => _user;
}

sealed class RecordingPush : INotificationPushService
{
    public List<(Guid UserId, NotificationMessageDto Message)> Sent { get; } = [];

    public Task SendToUserAsync(Guid userId, NotificationMessageDto notification, CancellationToken cancellationToken)
    {
        Sent.Add((userId, notification));
        return Task.CompletedTask;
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
