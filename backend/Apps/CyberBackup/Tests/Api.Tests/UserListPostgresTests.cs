using Api.Tests.Support;
using Dapper;
using Domain.User;
using Domain.User.Enums;
using Infrastructure;
using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Connection.Partial;
using Infrastructure.Database.Migrations;
using Infrastructure.Database.Migrations.Contracts;
using Infrastructure.Database.Options;
using Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;

namespace Api.Tests;

/// <summary>
/// Список пользователей с фильтрами (макет m07) и проверка занятых адресов для предпросмотра импорта (m08)
/// на настоящем PostgreSQL: фильтр группы берёт и студентов, и преподавателей группы, счётчики вкладок
/// не зависят от фильтра роли, группы строки собираются отдельным запросом только для страницы.
/// </summary>
public sealed class UserListPostgresTests : IAsyncLifetime
{
    private readonly Guid _group = Guid.NewGuid();
    private readonly Guid _otherGroup = Guid.NewGuid();
    private readonly string _schema = "user_list_" + Guid.NewGuid().ToString("N");
    private string _adminConnection = string.Empty;
    private UserRepository _repository = null!;

    public async Task InitializeAsync()
    {
        _adminConnection = Environment.GetEnvironmentVariable(PostgresFactAttribute.ConnectionVariable) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(_adminConnection))
        {
            return;
        }

        await using (var admin = new NpgsqlConnection(_adminConnection))
        {
            await PostgresTestSchemas.CreateAsync(admin, _schema);
        }

        var connection = new NpgsqlConnectionStringBuilder(_adminConnection) { SearchPath = _schema }.ConnectionString;
        IAsyncDbConnection db = new PostgresConnection(Options.Create(new PostgresOptions { ConnectionString = connection }));
        var services = new ServiceCollection();
        services.AddInfrastructure();
        services.AddSingleton(db);
        using (var provider = services.BuildServiceProvider())
        {
            foreach (var migration in MigrationOrdering.Order(provider.GetServices<IDatabaseMigration>()))
            {
                await migration.MigrateUp(CancellationToken.None);
            }
        }

        await db.ExecuteAsync(
            """
            INSERT INTO users (id, email, password, full_name, role, is_active, must_change_password, created_at, updated_at)
            VALUES ('00000000-0000-0000-0000-000000000001', 'kust@urfu.me', 'x', 'Куст Глеб', 0, true, false, now() - interval '3 day', now()),
                   ('00000000-0000-0000-0000-000000000002', 'Anna@urfu.me', 'x', 'Анна Иванова', 0, true, false, now() - interval '2 day', now()),
                   ('00000000-0000-0000-0000-000000000003', 'olga@urfu.me', 'x', 'Ольга Соколова', 0, false, false, now() - interval '1 day', now()),
                   ('00000000-0000-0000-0000-000000000004', 'teacher@urfu.ru', 'x', 'Ирина Смирнова', 1, true, false, now(), now()),
                   ('00000000-0000-0000-0000-000000000005', 'admin@urfu.ru', 'x', 'Администратор', 2, true, false, now(), now()),
                   ('00000000-0000-0000-0000-000000000006', 'root@urfu.ru', 'x', 'Суперадмин', 3, true, false, now(), now());
            INSERT INTO groups (id, name, created_at) VALUES (@Group, 'РИ-101', now()), (@OtherGroup, 'КБ-201', now());
            INSERT INTO user_groups (user_id, group_id) VALUES ('00000000-0000-0000-0000-000000000001', @Group),
                                                                 ('00000000-0000-0000-0000-000000000002', @Group),
                                                                 ('00000000-0000-0000-0000-000000000003', @OtherGroup);
            INSERT INTO teacher_groups (teacher_id, group_id, added_at_utc)
            VALUES ('00000000-0000-0000-0000-000000000004', @Group, now()), ('00000000-0000-0000-0000-000000000004', @OtherGroup, now());
            """,
            new { Group = _group, OtherGroup = _otherGroup },
            CancellationToken.None);

        _repository = new UserRepository(db);
    }

    public async Task DisposeAsync()
    {
        if (string.IsNullOrWhiteSpace(_adminConnection))
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(_adminConnection);
        await admin.ExecuteAsync($"DROP SCHEMA IF EXISTS {_schema} CASCADE");
    }

    [PostgresFact]
    public async Task Group_filter_returns_its_students_and_teachers_with_tab_counts_over_every_role()
    {
        var page = await _repository.GetListPageAsync(new UserListFilter(0, 10, null, [UserRole.Student], _group), CancellationToken.None);

        Assert.Equal(2, page.TotalCount);
        Assert.Equal(["Анна Иванова", "Куст Глеб"], page.Items.Select(x => x.FullName.Value));
        Assert.Equal(2, page.RoleCounts[UserRole.Student]);
        Assert.Equal(1, page.RoleCounts[UserRole.Teacher]);
        Assert.False(page.RoleCounts.ContainsKey(UserRole.Admin));
        Assert.All(page.Items, user => Assert.Equal(["РИ-101"], page.GroupNames[user.Id]));
    }

    [PostgresFact]
    public async Task Teacher_row_lists_every_group_they_teach_and_search_is_case_insensitive()
    {
        var page = await _repository.GetListPageAsync(new UserListFilter(0, 10, "%смирн%", null, null), CancellationToken.None);

        var teacher = Assert.Single(page.Items);
        Assert.Equal(["КБ-201", "РИ-101"], page.GroupNames[teacher.Id]);
    }

    [PostgresFact]
    public async Task Admin_tab_includes_super_admins_and_paging_applies()
    {
        var page = await _repository.GetListPageAsync(new UserListFilter(0, 1, null, [UserRole.Admin, UserRole.SuperAdmin], null),
            CancellationToken.None);

        Assert.Equal(2, page.TotalCount);
        Assert.Single(page.Items);
        Assert.Equal(3, page.RoleCounts[UserRole.Student]);
    }

    [PostgresFact]
    public async Task Taken_addresses_are_found_regardless_of_case()
    {
        var names = await _repository.GetFullNamesByEmailsAsync(["anna@urfu.me", "NEW@urfu.me"], CancellationToken.None);

        Assert.Equal("Анна Иванова", Assert.Single(names).Value);
        Assert.True(names.ContainsKey("anna@urfu.me"));
    }
}
