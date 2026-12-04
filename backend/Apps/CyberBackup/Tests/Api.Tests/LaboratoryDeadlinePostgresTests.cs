using Api.Tests.Support;
using Dapper;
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
/// Сроки работ для календаря (С11) на настоящем PostgreSQL: каждый видит только сроки доступных ему работ —
/// студент — опубликованные, которые он видит в списке работ (назначенные его группе или открытые всем у его преподавателя), преподаватель свои и своих групп, администратор все живые; окно и предел.
/// </summary>
public sealed class LaboratoryDeadlinePostgresTests : IAsyncLifetime
{
    private static readonly DateTimeOffset From = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset To = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly Guid _student = Guid.NewGuid();
    private readonly Guid _teacher = Guid.NewGuid();
    private readonly Guid _colleague = Guid.NewGuid();
    private readonly string _schema = "lab_deadline_" + Guid.NewGuid().ToString("N");
    private string _adminConnection = string.Empty;
    private LaboratoryRepository _repository = null!;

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

        var group = Guid.NewGuid();
        var otherGroup = Guid.NewGuid();
        await db.ExecuteAsync(
            """
            INSERT INTO users (id, email, password, full_name, role, is_active, must_change_password, created_at, updated_at)
            VALUES (@Teacher, 't@example.com', 'x', 'Преподаватель', 1, true, false, now(), now()),
                   (@Colleague, 'c@example.com', 'x', 'Коллега', 1, true, false, now(), now()),
                   (@Student, 's@example.com', 'x', 'Студент', 0, true, false, now(), now());
            INSERT INTO groups (id, name, created_at) VALUES (@Group, 'РИ-101', now()), (@OtherGroup, 'КБ-201', now());
            INSERT INTO teacher_groups (teacher_id, group_id, added_at_utc) VALUES (@Teacher, @Group, now());
            INSERT INTO user_groups (user_id, group_id) VALUES (@Student, @Group);
            INSERT INTO laboratory_works (id, title, short_description, description, narrative, goal, difficulty, block,
                                          max_points, has_flag, is_published, sort_order, create_date_utc, created_by_teacher_id, deadline_at_utc)
            VALUES (gen_random_uuid(), 'Открытая', '', '', '', '', 1, 'Веб', 10, false, true, 1, now(), @Colleague, '2026-12-09T18:59:00Z'),
                   (gen_random_uuid(), 'Моей группе', '', '', '', '', 1, 'Веб', 10, false, true, 2, now(), @Colleague, '2026-12-02T18:59:00Z'),
                   (gen_random_uuid(), 'Чужой группе', '', '', '', '', 1, 'Веб', 10, false, true, 3, now(), @Colleague, '2026-12-03T18:59:00Z'),
                   (gen_random_uuid(), 'Черновик', '', '', '', '', 1, 'Веб', 10, false, false, 4, now(), @Teacher, '2026-12-04T18:59:00Z'),
                   (gen_random_uuid(), 'В архиве', '', '', '', '', 1, 'Веб', 10, false, true, 5, now(), @Teacher, '2026-12-05T18:59:00Z'),
                   (gen_random_uuid(), 'Удалённая', '', '', '', '', 1, 'Веб', 10, false, true, 6, now(), @Teacher, '2026-12-06T18:59:00Z'),
                   (gen_random_uuid(), 'Вне окна', '', '', '', '', 1, 'Веб', 10, false, true, 7, now(), @Teacher, '2027-02-01T18:59:00Z'),
                   (gen_random_uuid(), 'Без срока', '', '', '', '', 1, 'Веб', 10, false, true, 8, now(), @Teacher, NULL),
                   (gen_random_uuid(), 'Открытая своего', '', '', '', '', 1, 'Веб', 10, false, true, 9, now(), @Teacher, '2026-12-08T18:59:00Z');
            UPDATE laboratory_works SET restrict_to_groups = true WHERE title IN ('Моей группе', 'Чужой группе');
            UPDATE laboratory_works SET archived_at_utc = now() WHERE title = 'В архиве';
            UPDATE laboratory_works SET delete_date_utc = now() WHERE title = 'Удалённая';
            INSERT INTO laboratory_groups (laboratory_work_id, group_id)
            SELECT id, @Group FROM laboratory_works WHERE title = 'Моей группе'
            UNION ALL SELECT id, @OtherGroup FROM laboratory_works WHERE title = 'Чужой группе';
            """,
            new { Teacher = _teacher, Colleague = _colleague, Student = _student, Group = group, OtherGroup = otherGroup },
            CancellationToken.None);

        _repository = new LaboratoryRepository(db);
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
    public async Task Student_sees_published_works_of_their_groups_ordered_by_deadline()
    {
        var titles = await Titles(_student, UserRole.Student);

        // «Открытая» — для всех групп, но её автор не ведёт группу студента (L-22): в списке работ её нет, в сроках тоже
        Assert.Equal(["Моей группе", "Открытая своего"], titles);
    }

    [PostgresFact]
    public async Task Teacher_sees_own_works_and_works_of_their_groups_including_drafts()
    {
        var titles = await Titles(_teacher, UserRole.Teacher);

        Assert.Equal(["Моей группе", "Черновик", "Открытая своего"], titles);
        Assert.Empty(await Titles(Guid.NewGuid(), UserRole.Teacher));
    }

    [PostgresFact]
    public async Task Administrator_sees_every_live_work_in_the_window_and_the_limit_applies()
    {
        Assert.Equal(["Моей группе", "Чужой группе", "Черновик", "Открытая своего", "Открытая"], await Titles(Guid.NewGuid(), UserRole.Admin));

        var limited = await _repository.GetDeadlinesAsync(Guid.NewGuid(), UserRole.SuperAdmin, From, To, 2, CancellationToken.None);
        Assert.Equal(2, limited.Count);
    }

    private async Task<string[]> Titles(Guid user, UserRole role) =>
        (await _repository.GetDeadlinesAsync(user, role, From, To, 500, CancellationToken.None)).Select(x => x.Title).ToArray();
}
