using Dapper;
using Domain.Repositories;
using Domain.User;
using Domain.User.Enums;
using Domain.User.ValueObjects;
using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Repositories.Models;

namespace Infrastructure.Repositories;

/// <inheritdoc />
public sealed class UserRepository : IUserRepository
{
    private readonly IAsyncDbConnection _connection;

    public UserRepository(IAsyncDbConnection connection)
    {
        _connection = connection;
    }

    /// <inheritdoc />
    public async Task CreateUserAsync(UserModel userModel, CancellationToken cancellationToken)
    {
        const string sql = """
                               INSERT INTO users (
                                   id, email, full_name, password, role, is_active,
                                   must_change_password, created_by, created_at, updated_at
                               )
                               VALUES (
                                   @Id, @Email, @FullName, @Password, @Role, @IsActive,
                                   @MustChangePassword, @CreatedBy, @CreatedAt, @UpdatedAt
                               )
                           """;

        await _connection.ExecuteAsync(sql, new
        {
            userModel.Id,
            Email = userModel.Email.Value,
            FullName = userModel.FullName.Value,
            Password = userModel.Password.Value,
            Role = (int) userModel.Role,
            userModel.IsActive,
            userModel.MustChangePassword,
            userModel.CreatedBy,
            userModel.CreatedAt,
            userModel.UpdatedAt
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<Guid>?> CreateUsersAsync(IReadOnlyCollection<UserModel> users, Guid? groupId,
        CancellationToken cancellationToken)
    {
        // Группа блокируется FOR SHARE до конца транзакции: её не удалят между проверкой и добавлением студентов
        const string groupSql = "SELECT EXISTS (SELECT 1 FROM groups WHERE id = @GroupId FOR SHARE);";

        // Один INSERT на всю пачку вместо проверки адреса, вставки и добавления в группу на каждого:
        // занятые адреса отсекаются по ix_users_email_lower, членство — ux_user_groups_user_id_group_id
        const string sql = """
            WITH input AS (
                SELECT * FROM unnest(@Ids, @Emails, @FullNames, @Passwords, @Roles, @MustChangePasswords, @CreatedAt)
                    AS t(id, email, full_name, password, role, must_change_password, created_at)
            ), inserted AS (
                INSERT INTO users (id, email, full_name, password, role, is_active, must_change_password, created_by,
                                   created_at, updated_at)
                SELECT i.id, i.email, i.full_name, i.password, i.role, true, i.must_change_password, @CreatedBy,
                       i.created_at, i.created_at
                FROM input i
                WHERE NOT EXISTS (SELECT 1 FROM users u WHERE LOWER(u.email) = LOWER(i.email))
                RETURNING id
            ), grouped AS (
                INSERT INTO user_groups (user_id, group_id)
                SELECT id, @GroupId FROM inserted WHERE @GroupId IS NOT NULL
                ON CONFLICT DO NOTHING
            )
            SELECT id FROM inserted;
            """;

        if (users.Count == 0)
        {
            return [];
        }

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        if (groupId is not null && !await connection.QuerySingleAsync<bool>(new CommandDefinition(groupSql,
                new { GroupId = groupId }, transaction, cancellationToken: cancellationToken)))
        {
            return null;
        }

        var created = (await connection.QueryAsync<Guid>(new CommandDefinition(sql, new
        {
            Ids = users.Select(x => x.Id).ToArray(),
            Emails = users.Select(x => x.Email.Value).ToArray(),
            FullNames = users.Select(x => x.FullName.Value).ToArray(),
            Passwords = users.Select(x => x.Password.Value).ToArray(),
            Roles = users.Select(x => (int)x.Role).ToArray(),
            MustChangePasswords = users.Select(x => x.MustChangePassword).ToArray(),
            CreatedAt = users.Select(x => x.CreatedAt).ToArray(),
            CreatedBy = users.First().CreatedBy,
            GroupId = groupId
        }, transaction, cancellationToken: cancellationToken))).ToList();

        await transaction.CommitAsync(cancellationToken);
        return created;
    }

    /// <inheritdoc />
    public async Task UpdateUserAsync(UserModel userModel, CancellationToken cancellationToken)
    {
        // Смена адреса снимает подтверждение и гасит ссылки, отправленные на прежний адрес (CB-20)
        const string sql = """
                               WITH previous AS (
                                   SELECT id, LOWER(email) <> LOWER(@Email) AS email_changed
                                   FROM users
                                   WHERE id = @Id
                                   FOR UPDATE
                               ), voided AS (
                                   UPDATE user_action_tokens t SET used_at_utc = @UpdatedAt
                                   FROM previous
                                   WHERE previous.email_changed AND t.user_id = previous.id AND t.used_at_utc IS NULL
                               )
                               UPDATE users
                               SET
                                   email = @Email,
                                   full_name = @FullName,
                                   password = @Password,
                                   role = @Role,
                                   is_active = @IsActive,
                                   must_change_password = @MustChangePassword,
                                   updated_at = @UpdatedAt,
                                   email_confirmed_at_utc = CASE WHEN previous.email_changed
                                       THEN NULL ELSE users.email_confirmed_at_utc END
                               FROM previous
                               WHERE users.id = previous.id
                           """;

        await _connection.ExecuteAsync(sql, new
        {
            userModel.Id,
            Email = userModel.Email.Value,
            FullName = userModel.FullName.Value,
            Password = userModel.Password.Value,
            Role = (int) userModel.Role,
            userModel.IsActive,
            userModel.MustChangePassword,
            userModel.UpdatedAt
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task MarkEmailConfirmedAsync(Guid userId, DateTimeOffset confirmedAtUtc, CancellationToken cancellationToken)
    {
        const string sql = """
                               UPDATE users
                               SET email_confirmed_at_utc = COALESCE(email_confirmed_at_utc, @ConfirmedAtUtc)
                               WHERE id = @UserId
                           """;

        await _connection.ExecuteAsync(sql, new { UserId = userId, ConfirmedAtUtc = confirmedAtUtc }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<string?> DeleteUserAsync(Guid id, CancellationToken cancellationToken)
    {
        const string sql = """
                               DELETE FROM users
                               WHERE id = @Id
                               RETURNING avatar_path
                           """;

        var avatarPath = await _connection.QueryFirstOrDefaultAsync<string?>(sql, new
        {
            Id = id
        }, cancellationToken);

        return avatarPath;
    }

    /// <inheritdoc />
    public async Task<UserAvatarState?> GetAvatarStateAsync(Guid userId, CancellationToken cancellationToken)
    {
        const string sql = """
                               SELECT
                                   avatar_path AS Path,
                                   avatar_updated_at AS UpdatedAt
                               FROM users
                               WHERE id = @UserId
                               LIMIT 1;
                           """;

        var state = await _connection.QueryFirstOrDefaultAsync<AvatarStateDbModel>(sql, new
        {
            UserId = userId
        }, cancellationToken);

        return state is null ? null : new UserAvatarState(state.Path, state.UpdatedAt);
    }

    /// <inheritdoc />
    public async Task<AvatarChangeResult> SetAvatarAsync(
        Guid userId,
        string avatarPath,
        DateTimeOffset avatarUpdatedAt,
        CancellationToken cancellationToken)
    {
        const string selectSql = """
                                     SELECT avatar_path
                                     FROM users
                                     WHERE id = @UserId
                                     FOR UPDATE;
                                 """;

        const string updateSql = """
                                     UPDATE users
                                     SET
                                         avatar_path = @AvatarPath,
                                         avatar_updated_at = @AvatarUpdatedAt
                                     WHERE id = @UserId;
                                 """;

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // Строка выбирается через QueryAsync, потому что у пользователя без аватара avatar_path равен NULL,
        // а отсутствие строки означает, что пользователя нет
        var rows = (await connection.QueryAsync<string?>(
            new CommandDefinition(selectSql, new { UserId = userId }, transaction, cancellationToken: cancellationToken))).ToList();

        if (rows.Count == 0)
        {
            await transaction.RollbackAsync(cancellationToken);

            return new AvatarChangeResult(UserFound: false, PreviousPath: null);
        }

        await connection.ExecuteAsync(new CommandDefinition(
            updateSql,
            new { UserId = userId, AvatarPath = avatarPath, AvatarUpdatedAt = avatarUpdatedAt },
            transaction,
            cancellationToken: cancellationToken));

        try
        {
            await transaction.CommitAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            // Ответ на COMMIT мог потеряться уже после применения транзакции
            throw new AvatarWriteOutcomeUnknownException(exception);
        }

        return new AvatarChangeResult(UserFound: true, PreviousPath: rows[0]);
    }

    /// <inheritdoc />
    public async Task<AvatarChangeResult> ClearAvatarAsync(Guid userId, CancellationToken cancellationToken)
    {
        const string selectSql = """
                                     SELECT avatar_path
                                     FROM users
                                     WHERE id = @UserId
                                     FOR UPDATE;
                                 """;

        const string updateSql = """
                                     UPDATE users
                                     SET
                                         avatar_path = NULL,
                                         avatar_updated_at = NULL
                                     WHERE id = @UserId;
                                 """;

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var rows = (await connection.QueryAsync<string?>(
            new CommandDefinition(selectSql, new { UserId = userId }, transaction, cancellationToken: cancellationToken))).ToList();

        if (rows.Count == 0)
        {
            await transaction.RollbackAsync(cancellationToken);

            return new AvatarChangeResult(UserFound: false, PreviousPath: null);
        }

        if (rows[0] is not null)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                updateSql,
                new { UserId = userId },
                transaction,
                cancellationToken: cancellationToken));
        }

        await transaction.CommitAsync(cancellationToken);

        return new AvatarChangeResult(UserFound: true, PreviousPath: rows[0]);
    }

    /// <inheritdoc />
    public async Task<bool> UpdateContactsAsync(
        Guid userId,
        PhoneNumber? phone,
        string? telegram,
        string? vk,
        string? about,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken)
    {
        const string sql = """
                               UPDATE users
                               SET
                                   phone = @Phone,
                                   telegram = @Telegram,
                                   vk = @Vk,
                                   about = @About,
                                   updated_at = @UpdatedAt
                               WHERE id = @UserId
                           """;

        var affected = await _connection.ExecuteAsync(sql, new
        {
            UserId = userId,
            Phone = phone?.Value,
            Telegram = telegram,
            Vk = vk,
            About = about,
            UpdatedAt = updatedAt
        }, cancellationToken);

        return affected > 0;
    }

    /// <inheritdoc />
    public async Task<UserModel?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        const string sql = """
                               SELECT
                                   id AS Id,
                                   email AS Email,
                                   full_name AS FullName,
                                   password AS Password,
                                   role AS Role,
                                   is_active AS IsActive,
                                   must_change_password AS MustChangePassword,
                                   created_by AS CreatedBy,
                                   created_at AS CreatedAt,
                                   updated_at AS UpdatedAt,
                                   avatar_path AS AvatarPath,
                                   avatar_updated_at AS AvatarUpdatedAt,
                                   phone AS Phone,
                                   telegram AS Telegram,
                                   vk AS Vk,
                                   about AS About
                               FROM users
                               WHERE id = @Id
                               LIMIT 1;
                           """;

        var user = await _connection.QueryFirstOrDefaultAsync<UserDbModel>(
            sql,
            new
            {
                Id = id
            },
            cancellationToken);

        return MapToModel(user);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<UserModel>> GetAllAsync(CancellationToken cancellationToken)
    {
        const string sql = """
                               SELECT
                                   id AS Id,
                                   email AS Email,
                                   full_name AS FullName,
                                   password AS Password,
                                   role AS Role,
                                   is_active AS IsActive,
                                   must_change_password AS MustChangePassword,
                                   created_by AS CreatedBy,
                                   created_at AS CreatedAt,
                                   updated_at AS UpdatedAt,
                                   avatar_path AS AvatarPath,
                                   avatar_updated_at AS AvatarUpdatedAt,
                                   phone AS Phone,
                                   telegram AS Telegram,
                                   vk AS Vk,
                                   about AS About
                               FROM users
                               ORDER BY created_at DESC;
                           """;

        var users = await _connection.QueryAsync<UserDbModel>(
            sql,
            null,
            cancellationToken);

        return users
            .Select(MapToModel)
            .Where(x => x is not null)
            .Select(x => x!)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<(IReadOnlyCollection<UserModel> Items, int TotalCount)> GetPageAsync(int offset, int limit,
        string? likePattern, CancellationToken cancellationToken)
    {
        // Без поиска страница читается по ix_users_role_created_at в нужном порядке; с поиском — фильтр по строкам
        // таблицы (пользователей тысячи, а не миллионы), подстрочный индекс потребовал бы расширения pg_trgm
        const string filter = """
                                  WHERE @Pattern IS NULL
                                     OR LOWER(full_name) LIKE @Pattern ESCAPE '\'
                                     OR LOWER(email) LIKE @Pattern ESCAPE '\'
                              """;
        const string sql = $"""
                               SELECT COUNT(*) FROM users {filter};
                               SELECT
                                   id AS Id,
                                   email AS Email,
                                   full_name AS FullName,
                                   password AS Password,
                                   role AS Role,
                                   is_active AS IsActive,
                                   must_change_password AS MustChangePassword,
                                   created_by AS CreatedBy,
                                   created_at AS CreatedAt,
                                   updated_at AS UpdatedAt,
                                   avatar_path AS AvatarPath,
                                   avatar_updated_at AS AvatarUpdatedAt,
                                   phone AS Phone,
                                   telegram AS Telegram,
                                   vk AS Vk,
                                   about AS About
                               FROM users
                               {filter}
                               ORDER BY role DESC, created_at DESC, id
                               OFFSET @Offset LIMIT @Limit;
                           """;

        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        using var grid = await connection.QueryMultipleAsync(new CommandDefinition(sql,
            new { Pattern = likePattern, Offset = offset, Limit = limit }, cancellationToken: cancellationToken));
        var total = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<UserDbModel>()).Select(MapToModel).ToList();

        return (items, total);
    }

    /// <inheritdoc />
    public async Task<UserListPage> GetListPageAsync(UserListFilter filter, CancellationToken cancellationToken)
    {
        // Без группы и поиска страница идёт по ix_users_role_created_at; группа — по ux_user_groups_user_id_group_id
        // и первичному ключу teacher_groups; счётчики вкладок — один GROUP BY по тому же фильтру без роли
        const string where = """
                                 WHERE (@Pattern IS NULL
                                        OR LOWER(u.full_name) LIKE @Pattern ESCAPE '\'
                                        OR LOWER(u.email) LIKE @Pattern ESCAPE '\')
                                   AND (@GroupId::uuid IS NULL
                                        OR EXISTS (SELECT 1 FROM user_groups ug WHERE ug.user_id = u.id AND ug.group_id = @GroupId)
                                        OR EXISTS (SELECT 1 FROM teacher_groups tg WHERE tg.teacher_id = u.id AND tg.group_id = @GroupId))
                             """;
        const string roleFilter = "AND (@Roles::int[] IS NULL OR u.role = ANY(@Roles))";
        const string sql = $"""
                               SELECT u.role AS "Role", COUNT(*)::int AS "Count" FROM users u {where} GROUP BY u.role;
                               SELECT COUNT(*) FROM users u {where} {roleFilter};
                               SELECT
                                   u.id AS Id,
                                   u.email AS Email,
                                   u.full_name AS FullName,
                                   u.password AS Password,
                                   u.role AS Role,
                                   u.is_active AS IsActive,
                                   u.must_change_password AS MustChangePassword,
                                   u.created_by AS CreatedBy,
                                   u.created_at AS CreatedAt,
                                   u.updated_at AS UpdatedAt,
                                   u.avatar_path AS AvatarPath,
                                   u.avatar_updated_at AS AvatarUpdatedAt,
                                   u.phone AS Phone,
                                   u.telegram AS Telegram,
                                   u.vk AS Vk,
                                   u.about AS About
                               FROM users u
                               {where} {roleFilter}
                               ORDER BY u.role DESC, u.created_at DESC, u.id
                               OFFSET @Offset LIMIT @Limit;
                           """;

        var roles = filter.Roles is { Count: > 0 } ? filter.Roles.Select(x => (int)x).ToArray() : null;
        await using var connection = await _connection.CreateConnectionAsync(cancellationToken);
        Dictionary<UserRole, int> counts;
        int total;
        List<UserModel> items;
        using (var grid = await connection.QueryMultipleAsync(new CommandDefinition(sql,
                   new { Pattern = filter.LikePattern, filter.GroupId, Roles = roles, filter.Offset, filter.Limit },
                   cancellationToken: cancellationToken)))
        {
            counts = (await grid.ReadAsync<(int Role, int Count)>()).ToDictionary(x => (UserRole)x.Role, x => x.Count);
            total = await grid.ReadSingleAsync<int>();
            items = (await grid.ReadAsync<UserDbModel>()).Select(MapToModel).Where(x => x is not null).Select(x => x!).ToList();
        }

        // Группы только строк страницы: студент — по user_groups, преподаватель — по teacher_groups
        var ids = items.Select(x => x.Id).ToArray();
        var groups = new List<(Guid UserId, string Name)>();
        if (ids.Length > 0) groups.AddRange(await connection.QueryAsync<(Guid UserId, string Name)>(new CommandDefinition("""
            SELECT ug.user_id AS "UserId", g.name AS "Name" FROM user_groups ug JOIN groups g ON g.id = ug.group_id
            WHERE ug.user_id = ANY(@Ids)
            UNION
            SELECT tg.teacher_id, g.name FROM teacher_groups tg JOIN groups g ON g.id = tg.group_id
            WHERE tg.teacher_id = ANY(@Ids)
            ORDER BY 2;
            """, new { Ids = ids }, cancellationToken: cancellationToken)));

        var names = groups.GroupBy(x => x.UserId)
            .ToDictionary(x => x.Key, x => (IReadOnlyList<string>)x.Select(g => g.Name).ToList());
        return new UserListPage(items, total, names, counts);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, string>> GetFullNamesByEmailsAsync(IReadOnlyCollection<string> emails,
        CancellationToken cancellationToken)
    {
        if (emails.Count == 0) return new Dictionary<string, string>();
        // ix_users_email_lower: один проход по индексу на все адреса файла
        var rows = await _connection.QueryAsync<(string Email, string FullName)>("""
            SELECT LOWER(email) AS "Email", full_name AS "FullName" FROM users WHERE LOWER(email) = ANY(@Emails);
            """, new { Emails = emails.Select(x => x.ToLowerInvariant()).Distinct().ToArray() }, cancellationToken);
        return rows.GroupBy(x => x.Email).ToDictionary(x => x.Key, x => x.First().FullName);
    }

    /// <inheritdoc />
    public async Task<bool> ExistsByEmailAsync(string email, CancellationToken cancellationToken)
    {
        const string sql = """
                               SELECT EXISTS (
                                   SELECT 1
                                   FROM users
                                   WHERE LOWER(email) = LOWER(@Email)
                               );
                           """;

        var exists = await _connection.QueryFirstOrDefaultAsync<bool>(
            sql,
            new
            {
                Email = email
            },
            cancellationToken);

        return exists;
    }

    /// <inheritdoc />
    public async Task<bool> ExistsByEmailForAnotherUserAsync(Guid userId, string email, CancellationToken cancellationToken)
    {
        const string sql = """
                               SELECT EXISTS (
                                   SELECT 1
                                   FROM users
                                   WHERE LOWER(email) = LOWER(@Email)
                                     AND id <> @UserId
                               );
                           """;

        var exists = await _connection.QueryFirstOrDefaultAsync<bool>(
            sql,
            new
            {
                UserId = userId,
                Email = email
            },
            cancellationToken);

        return exists;
    }

    /// <inheritdoc />
    public async Task<UserModel?> GetByEmailAsync(string email, CancellationToken cancellationToken)
    {
        const string sql = """
                               SELECT
                                   id AS Id,
                                   email AS Email,
                                   full_name AS FullName,
                                   password AS Password,
                                   role AS Role,
                                   is_active AS IsActive,
                                   must_change_password AS MustChangePassword,
                                   created_by AS CreatedBy,
                                   created_at AS CreatedAt,
                                   updated_at AS UpdatedAt,
                                   avatar_path AS AvatarPath,
                                   avatar_updated_at AS AvatarUpdatedAt,
                                   phone AS Phone,
                                   telegram AS Telegram,
                                   vk AS Vk,
                                   about AS About
                               FROM users
                               WHERE LOWER(email) = LOWER(@Email)
                               LIMIT 1;
                           """;

        var user = await _connection.QueryFirstOrDefaultAsync<UserDbModel>(
            sql,
            new
            {
                Email = email
            },
            cancellationToken);

        return MapToModel(user);
    }

    /// <inheritdoc />
    public async Task ChangePasswordAsync(Guid userId, PasswordHash passwordHash, CancellationToken cancellationToken)
    {
        const string sql = """
                               UPDATE users
                               SET
                                   password = @Password,
                                   must_change_password = false,
                                   updated_at = @UpdatedAt
                               WHERE id = @UserId
                           """;

        await _connection.ExecuteAsync(sql, new
        {
            UserId = userId,
            Password = passwordHash.Value,
            UpdatedAt = DateTimeOffset.UtcNow
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<Guid>> GetStudentIdsByTeacherAsync(Guid teacherId, CancellationToken cancellationToken)
    {
        const string sql = """
                               SELECT DISTINCT ug.user_id AS "Id"
                               FROM teacher_groups tg
                               JOIN user_groups ug ON ug.group_id = tg.group_id
                               JOIN users u ON u.id = ug.user_id AND u.role = @StudentRole
                               WHERE tg.teacher_id = @TeacherId;
                           """;

        var result = await _connection.QueryAsync<GuidDbModel>(
            sql,
            new { TeacherId = teacherId, StudentRole = (int)UserRole.Student },
            cancellationToken);
        return result.Select(x => x.Id).ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<Guid>> GetUserIdsByRolesAsync(IEnumerable<int> roles, CancellationToken cancellationToken)
    {
        const string sql = """
                               SELECT id AS "Id" FROM users WHERE role = ANY(@Roles);
                           """;

        var result = await _connection.QueryAsync<GuidDbModel>(sql, new { Roles = roles.ToArray() }, cancellationToken);
        return result.Select(x => x.Id).ToList();
    }

    private sealed class GuidDbModel
    {
        public Guid Id { get; init; }
    }

    /// <summary>
    /// Преобразовать db model в domain model
    /// </summary>
    private static UserModel? MapToModel(UserDbModel? user)
    {
        if (user is null)
        {
            return null;
        }

        return new UserModel(
            id: user.Id,
            email: new Email(user.Email),
            fullName: new FullName(user.FullName),
            password: new PasswordHash(user.Password),
            role: (UserRole) user.Role,
            isActive: user.IsActive,
            mustChangePassword: user.MustChangePassword,
            createdBy: user.CreatedBy,
            createdAt: user.CreatedAt,
            updatedAt: user.UpdatedAt,
            avatarPath: user.AvatarPath,
            avatarUpdatedAt: user.AvatarUpdatedAt,
            phone: PhoneNumber.TryParse(user.Phone, out var phone) ? phone : null,
            telegram: user.Telegram,
            vk: user.Vk,
            about: user.About);
    }

    private sealed class AvatarStateDbModel
    {
        public string? Path { get; init; }

        public DateTimeOffset? UpdatedAt { get; init; }
    }
}