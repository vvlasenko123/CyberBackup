using Application.Abstractions.Services.Groups;
using Application.Abstractions.Services.Groups.Contracts;
using Application.DTO.Groups;
using Dapper;
using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Exceptions;
using Npgsql;

namespace Infrastructure.Repositories;

/// <inheritdoc />
public sealed class GroupRepository : IGroupRepository
{
    private readonly IAsyncDbConnection _connection;

    public GroupRepository(IAsyncDbConnection connection)
    {
        _connection = connection;
    }

    public Task<IReadOnlyCollection<GetGroupListItemDto>> GetTeacherGroupsAsync(Guid teacherId, bool includeAll, CancellationToken cancellationToken)
        => _connection.QueryAsync<GetGroupListItemDto>("""
            SELECT g.id AS "Id", g.name AS "Name", g.created_at AS "CreatedAt",
                (SELECT COUNT(*)::int FROM user_groups ug WHERE ug.group_id = g.id) AS "StudentCount",
                (SELECT COUNT(*)::int FROM teacher_groups tg WHERE tg.group_id = g.id) AS "TeacherCount"
            FROM groups g
            WHERE @IncludeAll OR EXISTS (
                SELECT 1 FROM teacher_groups tg WHERE tg.group_id = g.id AND tg.teacher_id = @TeacherId
            )
            ORDER BY g.name;
            """, new { TeacherId = teacherId, IncludeAll = includeAll }, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<GetGroupListItemDto>> GetGroupsAsync(CancellationToken cancellationToken)
    {
        const string sql = """
                           SELECT
                               g.id          AS "Id",
                               g.name        AS "Name",
                               g.created_at  AS "CreatedAt",
                               COUNT(DISTINCT u_s.id)          AS "StudentCount",
                               COUNT(DISTINCT u_t.id)          AS "TeacherCount"
                           FROM groups g
                           LEFT JOIN user_groups    ug ON ug.group_id = g.id
                               LEFT JOIN users u_s ON u_s.id = ug.user_id
                           LEFT JOIN teacher_groups tg ON tg.group_id = g.id
                               LEFT JOIN users u_t ON u_t.id = tg.teacher_id
                           GROUP BY g.id, g.name, g.created_at
                           ORDER BY g.name;
                           """;

        var result = await _connection.QueryAsync<GetGroupListItemDto>(sql, null, cancellationToken);
        return result.ToList();
    }

    /// <inheritdoc />
    public async Task<Application.DTO.Laboratories.PagedResultDto<GetGroupListItemDto>> GetGroupsPageAsync(
        Application.DTO.PageQuery page, CancellationToken cancellationToken)
    {
        // Сначала страница групп по названию (ix_groups_name_id), затем счётчики только для неё:
        // студенты — ix_user_groups_group_id_user_id; teacher_groups мала (сотни строк), её читает seq scan
        const string sql = """
                           SELECT COUNT(*) FROM groups;
                           WITH page AS (
                               SELECT id, name, created_at FROM groups ORDER BY name, id OFFSET @Offset LIMIT @Limit
                           )
                           SELECT
                               p.id         AS "Id",
                               p.name       AS "Name",
                               p.created_at AS "CreatedAt",
                               (SELECT COUNT(*) FROM user_groups ug JOIN users u ON u.id = ug.user_id
                                WHERE ug.group_id = p.id) AS "StudentCount",
                               (SELECT COUNT(*) FROM teacher_groups tg JOIN users u ON u.id = tg.teacher_id
                                WHERE tg.group_id = p.id) AS "TeacherCount"
                           FROM page p
                           ORDER BY p.name, p.id;
                           """;

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        using var grid = await connection.QueryMultipleAsync(new CommandDefinition(sql,
            new { page.Offset, Limit = page.PageSize }, cancellationToken: cancellationToken));
        var total = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<GetGroupListItemDto>()).ToList();
        return new(items, total, page.Page, page.PageSize);
    }

    /// <inheritdoc />
    public async Task<GetGroupDetailsResponse?> GetGroupDetailsAsync(Guid groupId, CancellationToken cancellationToken)
    {
        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);

        var group = await connection.QueryFirstOrDefaultAsync<(Guid Id, string Name, DateTimeOffset CreatedAt)>(
            """
            SELECT id AS "Id", name AS "Name", created_at AS "CreatedAt"
            FROM groups
            WHERE id = @GroupId;
            """,
            new { GroupId = groupId });

        if (group == default)
            return null;

        var students = (await connection.QueryAsync<GroupMemberDto>(
            """
            SELECT
                u.id        AS "UserId",
                u.full_name AS "FullName",
                u.email     AS "Email"
            FROM user_groups ug
            JOIN users u ON u.id = ug.user_id
            WHERE ug.group_id = @GroupId
            ORDER BY u.full_name;
            """,
            new { GroupId = groupId })).ToList();

        var teachers = (await connection.QueryAsync<GroupMemberDto>(
            """
            SELECT
                u.id        AS "UserId",
                u.full_name AS "FullName",
                u.email     AS "Email"
            FROM teacher_groups tg
            JOIN users u ON u.id = tg.teacher_id
            WHERE tg.group_id = @GroupId
            ORDER BY u.full_name;
            """,
            new { GroupId = groupId })).ToList();

        return new GetGroupDetailsResponse
        {
            Id = group.Id,
            Name = group.Name,
            CreatedAt = group.CreatedAt,
            Students = students,
            Teachers = teachers
        };
    }

    /// <inheritdoc />
    public async Task<Guid> CreateGroupAsync(string name, CancellationToken cancellationToken)
    {
        var id = UUIDNext.Uuid.NewSequential();

        await _connection.ExecuteAsync(
            """
            INSERT INTO groups (id, name, created_at)
            VALUES (@Id, @Name, @CreatedAt);
            """,
            new { Id = id, Name = name, CreatedAt = DateTimeOffset.UtcNow },
            cancellationToken);

        return id;
    }

    /// <inheritdoc />
    public async Task RenameGroupAsync(Guid groupId, string name, CancellationToken cancellationToken)
    {
        var affected = await _connection.ExecuteAsync(
            "UPDATE groups SET name = @Name WHERE id = @GroupId;",
            new { GroupId = groupId, Name = name },
            cancellationToken);

        if (affected == 0)
            throw new GroupException(ErrorCodes.GroupNotFound, "Группа не найдена");
    }

    /// <inheritdoc />
    public async Task DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken)
    {
        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // user_groups не имеет FK на groups, удаляем вручную
        await connection.ExecuteAsync(
            "DELETE FROM user_groups WHERE group_id = @GroupId;",
            new { GroupId = groupId },
            transaction);

        // teacher_groups имеет ON DELETE CASCADE, но явно удаляем для надёжности
        await connection.ExecuteAsync(
            "DELETE FROM groups WHERE id = @GroupId;",
            new { GroupId = groupId },
            transaction);

        await transaction.CommitAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<GroupMemberDto>> GetUngroupedStudentsAsync(CancellationToken cancellationToken)
    {
        const string sql = """
                           SELECT
                               u.id        AS "UserId",
                               u.full_name AS "FullName",
                               u.email     AS "Email"
                           FROM users u
                           WHERE u.role = 0
                             AND NOT EXISTS (
                                 SELECT 1 FROM user_groups ug WHERE ug.user_id = u.id
                             )
                           ORDER BY u.full_name;
                           """;

        var result = await _connection.QueryAsync<GroupMemberDto>(sql, null, cancellationToken);
        return result.ToList();
    }

    /// <inheritdoc />
    public async Task<Application.DTO.Laboratories.PagedResultDto<GroupMemberDto>> GetUngroupedStudentsPageAsync(
        Application.DTO.PageQuery page, string? likePattern, CancellationToken cancellationToken)
    {
        // ix_users_students_full_name (частичный, role = 0) отдаёт студентов по ФИО, NOT EXISTS — ux_user_groups_user_id_group_id
        const string filter = """
                              FROM users u
                              WHERE u.role = 0
                                AND NOT EXISTS (SELECT 1 FROM user_groups ug WHERE ug.user_id = u.id)
                                AND (@Pattern IS NULL OR LOWER(u.full_name) LIKE @Pattern ESCAPE '\'
                                     OR LOWER(u.email) LIKE @Pattern ESCAPE '\')
                              """;
        const string sql = $"""
                            SELECT COUNT(*) {filter};
                            SELECT u.id AS "UserId", u.full_name AS "FullName", u.email AS "Email"
                            {filter}
                            ORDER BY u.full_name, u.id
                            OFFSET @Offset LIMIT @Limit;
                            """;

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        using var grid = await connection.QueryMultipleAsync(new CommandDefinition(sql,
            new { Pattern = likePattern, page.Offset, Limit = page.PageSize }, cancellationToken: cancellationToken));
        var total = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<GroupMemberDto>()).ToList();
        return new(items, total, page.Page, page.PageSize);
    }

    /// <inheritdoc />
    public async Task AddStudentToGroupAsync(Guid groupId, Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // Студент принадлежит ровно одной группе: убираем из текущей
        await connection.ExecuteAsync(
            "DELETE FROM user_groups WHERE user_id = @UserId;",
            new { UserId = userId },
            transaction);

        await connection.ExecuteAsync(
            """
            INSERT INTO user_groups (user_id, group_id)
            VALUES (@UserId, @GroupId)
            ON CONFLICT DO NOTHING;
            """,
            new { UserId = userId, GroupId = groupId },
            transaction);

        await transaction.CommitAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task AddStudentsToGroupAsync(Guid groupId, IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
            return;

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var ids = userIds.ToArray();

        // Студент принадлежит ровно одной группе: убираем из текущих
        await connection.ExecuteAsync(
            "DELETE FROM user_groups WHERE user_id = ANY(@UserIds);",
            new { UserIds = ids },
            transaction);

        await connection.ExecuteAsync(
            """
            INSERT INTO user_groups (user_id, group_id)
            SELECT unnest(@UserIds), @GroupId
            ON CONFLICT DO NOTHING;
            """,
            new { UserIds = ids, GroupId = groupId },
            transaction);

        await transaction.CommitAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task RemoveStudentFromGroupAsync(Guid groupId, Guid userId, CancellationToken cancellationToken)
        => _connection.ExecuteAsync(
            "DELETE FROM user_groups WHERE user_id = @UserId AND group_id = @GroupId;",
            new { UserId = userId, GroupId = groupId },
            cancellationToken);

    /// <inheritdoc />
    public Task AddTeacherToGroupAsync(Guid groupId, Guid userId, CancellationToken cancellationToken)
        => AddTeachersToGroupAsync(groupId, [userId], cancellationToken);

    /// <inheritdoc />
    public async Task AddTeachersToGroupAsync(Guid groupId, IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
            return;

        try
        {
            await _connection.ExecuteAsync(
                """
                INSERT INTO teacher_groups (teacher_id, group_id, added_at_utc)
                SELECT unnest(@UserIds), @GroupId, @AddedAt
                ON CONFLICT (teacher_id, group_id) DO NOTHING;
                """,
                new { UserIds = userIds.ToArray(), GroupId = groupId, AddedAt = DateTimeOffset.UtcNow },
                cancellationToken);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation &&
                                           ex.ConstraintName == "teacher_groups_group_id_fkey")
        {
            throw new GroupException(ErrorCodes.GroupNotFound, "Группа не найдена");
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation &&
                                           ex.ConstraintName == "teacher_groups_teacher_id_fkey")
        {
            throw new GroupException(ErrorCodes.GroupMemberNotFound, "Преподаватель не найден");
        }
    }

    /// <inheritdoc />
    public Task RemoveTeacherFromGroupAsync(Guid groupId, Guid userId, CancellationToken cancellationToken)
        => _connection.ExecuteAsync(
            "DELETE FROM teacher_groups WHERE teacher_id = @UserId AND group_id = @GroupId;",
            new { UserId = userId, GroupId = groupId },
            cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<GroupLaboratoryDto>?> GetGroupLaboratoriesAsync(Guid groupId, int limit,
        CancellationToken cancellationToken)
    {
        // Работы группы по тому же правилу, что видят её студенты (LaboratoryVisibilitySql.VisibleToGroup): назначенные
        // группе (черновики — с отметкой, в счётчик «назначено» их не берёт клиент) и опубликованные открытые всем
        // у преподавателя этой группы; архивные и удалённые не показываются.
        // Сдача считается одним проходом по отчётам каждой работы (ix_laboratory_reports_work_status)
        // с отбором студентов группы по ux_user_groups_user_id_group_id
        const string sql = $"""
            SELECT EXISTS (SELECT 1 FROM groups WHERE id = @GroupId);
            SELECT
                lw.id AS "LaboratoryId",
                lw.title AS "Title",
                lw.deadline_at_utc AS "DeadlineAtUtc",
                lw.is_published AS "IsPublished",
                NOT lw.restrict_to_groups AS "AssignedToAll",
                members.total AS "Students",
                COALESCE(progress.submitted, 0) AS "Submitted",
                COALESCE(progress.accepted, 0) AS "Accepted"
            FROM laboratory_works lw
            CROSS JOIN (
                SELECT COUNT(*)::int AS total FROM user_groups ug JOIN users u ON u.id = ug.user_id AND u.role = 0
                WHERE ug.group_id = @GroupId
            ) members
            LEFT JOIN LATERAL (
                SELECT COUNT(*) FILTER (WHERE r.status IN (1, 2, 3, 4))::int AS submitted,
                       COUNT(*) FILTER (WHERE r.status = 4)::int AS accepted
                FROM laboratory_reports r
                JOIN user_groups ug ON ug.user_id = r.student_id AND ug.group_id = @GroupId
                WHERE r.laboratory_work_id = lw.id
            ) progress ON true
            WHERE lw.delete_date_utc IS NULL AND lw.archived_at_utc IS NULL
              AND (lw.restrict_to_groups OR lw.is_published)
              AND {LaboratoryVisibilitySql.VisibleToGroup}
            ORDER BY lw.deadline_at_utc NULLS LAST, lw.title, lw.id
            LIMIT @Limit;
            """;

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        using var grid = await connection.QueryMultipleAsync(new CommandDefinition(sql,
            new { GroupId = groupId, Limit = limit }, cancellationToken: cancellationToken));
        if (!await grid.ReadSingleAsync<bool>()) return null;
        return (await grid.ReadAsync<GroupLaboratoryDto>()).ToList();
    }
}
