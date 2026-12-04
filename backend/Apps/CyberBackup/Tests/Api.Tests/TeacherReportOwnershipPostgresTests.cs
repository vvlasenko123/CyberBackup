using Api.Tests.Support;
using Application.Abstractions.Services.Laboratories;
using Application.DTO.Laboratories;
using Dapper;
using Domain.Laboratories.Enums;
using Infrastructure;
using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Connection.Partial;
using Infrastructure.Database.Migrations;
using Infrastructure.Database.Migrations.Contracts;
using Infrastructure.Database.Options;
using Infrastructure.Exceptions;
using Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;

namespace Api.Tests;

/// <summary>
/// Карточка отчёта, файл и проверка доступны преподавателю, только если работа его
/// (как и в списке отчётов), а не любому преподавателю группы студента.
/// Схема — настоящие миграции в отдельной схеме БД.
/// </summary>
public sealed class TeacherReportOwnershipPostgresTests : IAsyncLifetime
{
    private readonly Guid _author = Guid.NewGuid();
    private readonly Guid _coTeacher = Guid.NewGuid();
    private readonly Guid _student = Guid.NewGuid();
    private readonly Guid _reportId = Guid.NewGuid();
    private readonly Guid _versionId = Guid.NewGuid();
    private readonly string _schema = "report_owner_" + Guid.NewGuid().ToString("N");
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

        var connectionString = new NpgsqlConnectionStringBuilder(_adminConnection) { SearchPath = _schema }.ConnectionString;
        IAsyncDbConnection db = new PostgresConnection(Options.Create(new PostgresOptions { ConnectionString = connectionString }));

        // Порядок регистрации из InfrastructureStartUp + та же сортировка, что при старте сервиса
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

        var groupId = Guid.NewGuid();
        var labId = Guid.NewGuid();
        await db.ExecuteAsync(
            """
            INSERT INTO users (id, email, password, full_name, role, is_active, must_change_password, created_at, updated_at)
            VALUES (@Author, 'author@example.com', 'x', 'Автор', 1, true, false, now(), now()),
                   (@CoTeacher, 'co@example.com', 'x', 'Второй преподаватель', 1, true, false, now(), now()),
                   (@Student, 'student@example.com', 'x', 'Студент', 0, true, false, now(), now());
            INSERT INTO groups (id, name, created_at) VALUES (@GroupId, 'РИ-1', now());
            INSERT INTO teacher_groups (teacher_id, group_id, added_at_utc)
            VALUES (@Author, @GroupId, now()), (@CoTeacher, @GroupId, now());
            INSERT INTO user_groups (user_id, group_id) VALUES (@Student, @GroupId);
            INSERT INTO laboratory_works (id, title, short_description, description, narrative, goal, difficulty, block,
                                          max_points, has_flag, is_published, sort_order, create_date_utc, created_by_teacher_id)
            VALUES (@LabId, 'Работа автора', '', '', '', '', 1, 'Блок', 10, false, true, 1, now(), @Author);
            INSERT INTO laboratory_reports (id, student_id, laboratory_work_id, status, current_version_number,
                                            allow_resubmit, create_date_utc)
            VALUES (@ReportId, @Student, @LabId, @Submitted, 1, false, now());
            INSERT INTO laboratory_report_versions (id, laboratory_report_id, version_number, storage_path,
                                                    original_file_name, content_type, file_size_bytes, status, create_date_utc)
            VALUES (@VersionId, @ReportId, 1, 'laboratory-reports/x', 'report.pdf', 'application/pdf', 10, @Submitted, now());
            """,
            new
            {
                Author = _author, CoTeacher = _coTeacher, Student = _student, GroupId = groupId, LabId = labId,
                ReportId = _reportId, VersionId = _versionId, Submitted = (int)LaboratoryReportStatus.Submitted,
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

        await using var admin = new NpgsqlConnection(_adminConnection);
        await admin.ExecuteAsync($"DROP SCHEMA IF EXISTS {_schema} CASCADE");
    }

    [PostgresFact]
    public async Task Author_and_admin_see_report_details_and_file()
    {
        Assert.NotNull(await _repository.GetTeacherReportDetailsAsync(_reportId, _author, false, CancellationToken.None));
        Assert.NotNull(await _repository.GetReportFileAsync(_reportId, _versionId, _author, false, CancellationToken.None));
        Assert.NotNull(await _repository.GetTeacherReportDetailsAsync(_reportId, Guid.NewGuid(), true, CancellationToken.None));
        Assert.NotNull(await _repository.GetReportFileAsync(_reportId, _versionId, Guid.NewGuid(), true, CancellationToken.None));
    }

    [PostgresFact]
    public async Task Other_teacher_of_the_same_group_cannot_open_report_or_file()
    {
        Assert.Null(await _repository.GetTeacherReportDetailsAsync(_reportId, _coTeacher, false, CancellationToken.None));
        Assert.Null(await _repository.GetReportFileAsync(_reportId, _versionId, _coTeacher, false, CancellationToken.None));
    }

    [PostgresFact]
    public async Task Other_teacher_of_the_same_group_cannot_review_report()
    {
        var request = new ReviewLaboratoryReportRequest { Status = LaboratoryReportStatus.Accepted, Points = 999 };

        var foreign = await Assert.ThrowsAsync<LaboratoryException>(() =>
            _repository.ReviewReportAsync(_coTeacher, false, _reportId, request, CancellationToken.None));
        Assert.Equal(ErrorCodes.LaboratoryReportNotFound, foreign.Code);

        // Автор проходит проверку владения и упирается уже в валидацию баллов
        var own = await Assert.ThrowsAsync<LaboratoryException>(() =>
            _repository.ReviewReportAsync(_author, false, _reportId, request, CancellationToken.None));
        Assert.Equal(ErrorCodes.LaboratoryReviewPointsOutOfRange, own.Code);
    }
}
