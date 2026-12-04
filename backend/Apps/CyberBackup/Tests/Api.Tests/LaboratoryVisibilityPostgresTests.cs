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
/// L-22: работа «для всех групп» видна студенту, только если её автор ведёт группу студента. Правило одно
/// для списка, карточки, проверки доступа (флаг, отчёт) и ведомости — студент не открывает по ссылке работу,
/// которой нет в его списке.
/// </summary>
public sealed class LaboratoryVisibilityPostgresTests : IAsyncLifetime
{
    private static readonly Guid Own = Guid.Parse("00000000-0000-0000-0000-000000000101");
    private static readonly Guid Foreign = Guid.Parse("00000000-0000-0000-0000-000000000102");
    private static readonly Guid Assigned = Guid.Parse("00000000-0000-0000-0000-000000000103");

    private readonly Guid _student = Guid.NewGuid();
    private readonly string _schema = "lab_visibility_" + Guid.NewGuid().ToString("N");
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

        await db.ExecuteAsync(
            """
            INSERT INTO users (id, email, password, full_name, role, is_active, must_change_password, created_at, updated_at)
            VALUES (@Teacher, 't@example.com', 'x', 'Свой преподаватель', 1, true, false, now(), now()),
                   (@Stranger, 'u@example.com', 'x', 'Чужой преподаватель', 1, true, false, now(), now()),
                   (@Student, 's@example.com', 'x', 'Студент', 0, true, false, now(), now());
            INSERT INTO groups (id, name, created_at) VALUES (@Group, 'РИ-101', now()), (@OtherGroup, 'КБ-201', now());
            INSERT INTO teacher_groups (teacher_id, group_id, added_at_utc)
            VALUES (@Teacher, @Group, now()), (@Stranger, @OtherGroup, now());
            INSERT INTO user_groups (user_id, group_id) VALUES (@Student, @Group);
            INSERT INTO laboratory_works (id, title, short_description, description, narrative, goal, difficulty, block,
                                          max_points, has_flag, is_published, sort_order, create_date_utc, created_by_teacher_id)
            VALUES (@Own, 'Открытая своего', '', '', '', '', 1, 'Веб', 10, false, true, 1, now(), @Teacher),
                   (@Foreign, 'Открытая чужого', '', '', '', '', 1, 'Веб', 10, false, true, 2, now(), @Stranger),
                   (@Assigned, 'Назначена группе чужим', '', '', '', '', 1, 'Веб', 10, false, true, 3, now(), @Stranger);
            UPDATE laboratory_works SET restrict_to_groups = true WHERE id = @Assigned;
            INSERT INTO laboratory_groups (laboratory_work_id, group_id) VALUES (@Assigned, @Group);
            """,
            new
            {
                Teacher = Guid.NewGuid(), Stranger = Guid.NewGuid(), Student = _student,
                Group = Guid.NewGuid(), OtherGroup = Guid.NewGuid(), Own, Foreign, Assigned,
            },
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
    public async Task List_shows_open_works_of_own_teacher_and_works_assigned_to_the_group()
    {
        var page = await _repository.GetStudentLaboratoriesAsync(_student, new GetLaboratoryListRequest { PageSize = 50 },
            CancellationToken.None);

        Assert.Equal(["Назначена группе чужим", "Открытая своего"], page.Items.Select(x => x.Title).Order());
    }

    [PostgresFact]
    public async Task Open_work_of_a_teacher_who_does_not_teach_the_group_cannot_be_opened_or_submitted()
    {
        Assert.True(await _repository.CanAccessLaboratoryAsync(_student, Own, CancellationToken.None));
        Assert.True(await _repository.CanAccessLaboratoryAsync(_student, Assigned, CancellationToken.None));
        Assert.False(await _repository.CanAccessLaboratoryAsync(_student, Foreign, CancellationToken.None));

        Assert.NotNull(await _repository.GetStudentLaboratoryDetailsAsync(_student, Own, CancellationToken.None));
        Assert.Null(await _repository.GetStudentLaboratoryDetailsAsync(_student, Foreign, CancellationToken.None));
    }

    [PostgresFact]
    public async Task Student_gradebook_lists_the_same_works_as_the_list()
    {
        var gradebook = await _repository.GetMyGradebookAsync(_student, CancellationToken.None);

        Assert.NotNull(gradebook);
        Assert.Equal(["Назначена группе чужим", "Открытая своего"], gradebook.Laboratories.Select(x => x.Title).Order());
    }
}
