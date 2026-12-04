using Api.Tests.Support;
using Application.DTO.Laboratories;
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
/// Уникальность членства в группе (EXTRA): миграция убирает дубли user_groups, после неё ведомость не удваивает
/// баллы, а повторное добавление студента не создаёт второй строки. Только при заданном CYBERBACKUP_TEST_POSTGRES
/// </summary>
public sealed class UserGroupsMembershipPostgresTests : IAsyncLifetime
{
    private const string MigrationId = "AddUserGroupsUniqueMembership_202612030101";

    private readonly string _schema = "user_groups_" + Guid.NewGuid().ToString("N");
    private readonly Guid _teacher = Guid.NewGuid();
    private readonly Guid _group = Guid.NewGuid();
    private readonly Guid _student = Guid.NewGuid();
    private readonly Guid _other = Guid.NewGuid();
    private string _adminConnection = string.Empty;
    private IAsyncDbConnection _db = null!;
    private IDatabaseMigration _migration = null!;

    public async Task InitializeAsync()
    {
        _adminConnection = Environment.GetEnvironmentVariable(PostgresFactAttribute.ConnectionVariable) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(_adminConnection))
        {
            return;
        }

        await using (var admin = new NpgsqlConnection(_adminConnection))
        {
            await admin.ExecuteAsync($"CREATE SCHEMA {_schema}");
        }

        var connectionString = new NpgsqlConnectionStringBuilder(_adminConnection) { SearchPath = _schema }.ConnectionString;
        _db = new PostgresConnection(Options.Create(new PostgresOptions { ConnectionString = connectionString }));

        var services = new ServiceCollection();
        services.AddInfrastructure();
        services.AddSingleton(_db);
        using var provider = services.BuildServiceProvider();
        var migrations = MigrationOrdering.Order(provider.GetServices<IDatabaseMigration>());
        _migration = migrations.Single(x => x.Id == MigrationId);

        // Схема как до миграции: дубли ещё возможны
        foreach (var migration in migrations.Where(x => x.Id != MigrationId))
        {
            await migration.MigrateUp(CancellationToken.None);
        }

        await _db.ExecuteAsync("""
            INSERT INTO users (id, email, password, full_name, role, is_active, must_change_password, created_at, updated_at)
            VALUES (@Teacher, 't@example.com', 'x', 'Преподаватель', 1, true, false, now(), now()),
                   (@Student, 's@example.com', 'x', 'Студент А', 0, true, false, now(), now()),
                   (@Other, 'o@example.com', 'x', 'Студент Б', 0, true, false, now(), now());
            INSERT INTO groups (id, name, created_at) VALUES (@Group, 'УГ-1', now());
            INSERT INTO teacher_groups (teacher_id, group_id, added_at_utc) VALUES (@Teacher, @Group, now());
            -- Дубли, оставшиеся от параллельного добавления
            INSERT INTO user_groups (user_id, group_id) VALUES (@Student, @Group), (@Student, @Group), (@Student, @Group),
                                                               (@Other, @Group);
            INSERT INTO laboratory_works (id, title, short_description, description, narrative, goal, difficulty, block,
                                          max_points, has_flag, is_published, sort_order, create_date_utc, created_by_teacher_id)
            VALUES (@Lab, 'Работа', '', '', '', '', 1, 'Блок', 10, false, true, 1, now(), @Teacher);
            INSERT INTO laboratory_reports (id, student_id, laboratory_work_id, status, current_version_number, points,
                                            allow_resubmit, create_date_utc)
            VALUES (gen_random_uuid(), @Student, @Lab, 4, 1, 7, false, now());
            """, new { Teacher = _teacher, Student = _student, Other = _other, Group = _group, Lab = Guid.NewGuid() },
            CancellationToken.None);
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
    public async Task Migration_removes_duplicates_and_gradebook_no_longer_multiplies_points()
    {
        await _migration.MigrateUp(CancellationToken.None);

        Assert.Equal(2, await Count("SELECT count(*) FROM user_groups"));
        Assert.Equal(1, await Count("SELECT count(*) FROM pg_indexes WHERE schemaname = current_schema() AND indexname = 'ux_user_groups_user_id_group_id'"));
        Assert.Equal(0, await Count("SELECT count(*) FROM pg_indexes WHERE schemaname = current_schema() AND indexname = 'ix_user_groups_user_id_group_id'"));

        var gradebook = await new LaboratoryRepository(_db).GetTeacherGradebookAsync(
            new GetTeacherGradebookRequest { Page = 1, PageSize = 20 }, _teacher, includeAll: false, CancellationToken.None);
        Assert.Equal(2, gradebook.TotalCount);
        var row = Assert.Single(gradebook.Items, x => x.StudentId == _student);
        Assert.Equal(7, row.TotalPoints);
        Assert.Equal(1, row.CompletedLaboratories);

        var updated = await new LaboratoryRepository(_db).UpdateGradebookAsync(_teacher, _student,
            new UpdateTeacherGradebookRequest { LessonsAttended = 3, TotalLessons = 4 }, includeAll: false,
            CancellationToken.None);
        Assert.Equal(7, updated.TotalPoints);
        Assert.Equal(75m, updated.AttendancePercent);
    }

    [PostgresFact]
    public async Task Adding_the_same_member_again_keeps_one_row_and_down_up_is_repeatable()
    {
        await _migration.MigrateUp(CancellationToken.None);
        var groups = new GroupRepository(_db);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            groups.AddStudentsToGroupAsync(_group, [_student, _student, _other], CancellationToken.None)));
        await groups.AddStudentToGroupAsync(_group, _student, CancellationToken.None);

        Assert.Equal(2, await Count("SELECT count(*) FROM user_groups"));
        await Assert.ThrowsAsync<PostgresException>(() => _db.ExecuteAsync(
            "INSERT INTO user_groups (user_id, group_id) VALUES (@Student, @Group)",
            new { Student = _student, Group = _group }, CancellationToken.None));

        await _migration.MigrateDown(CancellationToken.None);
        Assert.Equal(1, await Count("SELECT count(*) FROM pg_indexes WHERE schemaname = current_schema() AND indexname = 'ix_user_groups_user_id_group_id'"));
        await _migration.MigrateUp(CancellationToken.None);
        Assert.Equal(1, await Count("SELECT count(*) FROM pg_indexes WHERE schemaname = current_schema() AND indexname = 'ux_user_groups_user_id_group_id'"));
    }

    private Task<long> Count(string sql) => _db.QueryFirstOrDefaultAsync<long>(sql, null, CancellationToken.None);
}
