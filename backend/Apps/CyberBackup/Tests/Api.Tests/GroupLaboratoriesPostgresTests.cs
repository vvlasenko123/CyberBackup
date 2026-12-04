using Api.Tests.Support;
using Dapper;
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
/// Работы группы (макет m13) на настоящем PostgreSQL: назначенные явно и открытые всем, без архивных, удалённых
/// и назначенных другой группе; сдача считается только по студентам этой группы; несуществующая группа — null.
/// </summary>
public sealed class GroupLaboratoriesPostgresTests : IAsyncLifetime
{
    private readonly Guid _group = Guid.NewGuid();
    private readonly string _schema = "group_labs_" + Guid.NewGuid().ToString("N");
    private string _adminConnection = string.Empty;
    private GroupRepository _repository = null!;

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

        var other = Guid.NewGuid();
        await db.ExecuteAsync(
            """
            INSERT INTO users (id, email, password, full_name, role, is_active, must_change_password, created_at, updated_at)
            VALUES ('00000000-0000-0000-0000-0000000000a1', 'a@x.ru', 'x', 'А', 0, true, false, now(), now()),
                   ('00000000-0000-0000-0000-0000000000a2', 'b@x.ru', 'x', 'Б', 0, true, false, now(), now()),
                   ('00000000-0000-0000-0000-0000000000a3', 'c@x.ru', 'x', 'В', 0, true, false, now(), now()),
                   ('00000000-0000-0000-0000-0000000000b1', 'o@x.ru', 'x', 'Чужой', 0, true, false, now(), now());
            INSERT INTO users (id, email, password, full_name, role, is_active, must_change_password, created_at, updated_at)
            VALUES (@Teacher, 't@x.ru', 'x', 'Преподаватель', 1, true, false, now(), now()),
                   (@Stranger, 'u@x.ru', 'x', 'Другой преподаватель', 1, true, false, now(), now());
            INSERT INTO groups (id, name, created_at) VALUES (@Group, 'РИ-101', now()), (@Other, 'КБ-201', now());
            INSERT INTO teacher_groups (teacher_id, group_id, added_at_utc) VALUES (@Teacher, @Group, now()), (@Stranger, @Other, now());
            INSERT INTO user_groups (user_id, group_id) VALUES ('00000000-0000-0000-0000-0000000000a1', @Group),
                ('00000000-0000-0000-0000-0000000000a2', @Group), ('00000000-0000-0000-0000-0000000000a3', @Group),
                ('00000000-0000-0000-0000-0000000000b1', @Other);
            INSERT INTO laboratory_works (id, title, short_description, description, narrative, goal, difficulty, block,
                                          max_points, has_flag, is_published, sort_order, create_date_utc, deadline_at_utc, created_by_teacher_id)
            VALUES ('00000000-0000-0000-0000-000000000001', 'SQL Workshop', '', '', '', '', 1, 'Веб', 10, false, true, 1, now(), '2026-11-25T18:59:00Z', @Teacher),
                   ('00000000-0000-0000-0000-000000000002', 'Buffer Overflow', '', '', '', '', 1, 'Веб', 10, false, false, 2, now(), NULL, @Teacher),
                   ('00000000-0000-0000-0000-000000000003', 'Для всех', '', '', '', '', 1, 'Веб', 10, false, true, 3, now(), '2026-12-02T18:59:00Z', @Teacher),
                   ('00000000-0000-0000-0000-000000000004', 'Только КБ', '', '', '', '', 1, 'Веб', 10, false, true, 4, now(), NULL, @Teacher),
                   ('00000000-0000-0000-0000-000000000005', 'Архив', '', '', '', '', 1, 'Веб', 10, false, true, 5, now(), NULL, @Teacher),
                   ('00000000-0000-0000-0000-000000000006', 'Для всех у другого', '', '', '', '', 1, 'Веб', 10, false, true, 6, now(), NULL, @Stranger),
                   ('00000000-0000-0000-0000-000000000007', 'Черновик для всех', '', '', '', '', 1, 'Веб', 10, false, false, 7, now(), NULL, @Teacher);
            UPDATE laboratory_works SET restrict_to_groups = true
            WHERE id IN ('00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-000000000002',
                         '00000000-0000-0000-0000-000000000004', '00000000-0000-0000-0000-000000000005');
            UPDATE laboratory_works SET archived_at_utc = now() WHERE id = '00000000-0000-0000-0000-000000000005';
            INSERT INTO laboratory_groups (laboratory_work_id, group_id)
            VALUES ('00000000-0000-0000-0000-000000000001', @Group), ('00000000-0000-0000-0000-000000000002', @Group),
                   ('00000000-0000-0000-0000-000000000004', @Other), ('00000000-0000-0000-0000-000000000005', @Group);
            INSERT INTO laboratory_reports (id, student_id, laboratory_work_id, status, points, current_version_number, allow_resubmit, create_date_utc)
            VALUES (gen_random_uuid(), '00000000-0000-0000-0000-0000000000a1', '00000000-0000-0000-0000-000000000001', 4, 9, 1, false, now()),
                   (gen_random_uuid(), '00000000-0000-0000-0000-0000000000a2', '00000000-0000-0000-0000-000000000001', 1, NULL, 1, false, now()),
                   (gen_random_uuid(), '00000000-0000-0000-0000-0000000000a3', '00000000-0000-0000-0000-000000000001', 0, NULL, 1, false, now()),
                   (gen_random_uuid(), '00000000-0000-0000-0000-0000000000b1', '00000000-0000-0000-0000-000000000003', 4, 9, 1, false, now());
            """,
            new { Group = _group, Other = other, Teacher = Guid.NewGuid(), Stranger = Guid.NewGuid() },
            CancellationToken.None);

        _repository = new GroupRepository(db);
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
    public async Task Lists_assigned_and_open_works_by_deadline_with_the_groups_own_progress()
    {
        var works = await _repository.GetGroupLaboratoriesAsync(_group, 200, CancellationToken.None);

        Assert.NotNull(works);
        // «Для всех у другого» не видна студентам группы (её автор группу не ведёт), «Черновик для всех» не опубликован (L-22)
        Assert.Equal(["SQL Workshop", "Для всех", "Buffer Overflow"], works.Select(x => x.Title));
        var sql = works.First();
        Assert.Equal((3, 2, 1, false), (sql.Students, sql.Submitted, sql.Accepted, sql.AssignedToAll));
        // Отчёт студента другой группы не считается сдачей этой группы
        Assert.Equal(0, works.Single(x => x.Title == "Для всех").Submitted);
        Assert.True(works.Single(x => x.Title == "Для всех").AssignedToAll);
        Assert.False(works.Single(x => x.Title == "Buffer Overflow").IsPublished);
    }

    [PostgresFact]
    public async Task Missing_group_is_null_and_the_limit_applies()
    {
        Assert.Null(await _repository.GetGroupLaboratoriesAsync(Guid.NewGuid(), 200, CancellationToken.None));
        Assert.Single((await _repository.GetGroupLaboratoriesAsync(_group, 1, CancellationToken.None))!);
    }
}
