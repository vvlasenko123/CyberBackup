using Api.Tests.Support;
using Application.DTO.Laboratories;
using Dapper;
using Domain.Laboratories.Enums;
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
/// Очередь «Проверка» и матрица ведомости на настоящем PostgreSQL (редизайн, волна 1):
/// права те же, что у списка отчётов и ведомости (автор работы и группы преподавателя; admin — всё),
/// очередь идёт от старых к новым, сводка считает вкладки одним запросом, матрица — только работы, назначенные группе.
/// </summary>
public sealed class ReviewQueueMatrixPostgresTests : IAsyncLifetime
{
    private readonly Guid _author = Guid.NewGuid();
    private readonly Guid _otherTeacher = Guid.NewGuid();
    private readonly Guid _first = Guid.NewGuid();
    private readonly Guid _second = Guid.NewGuid();
    private readonly Guid _stranger = Guid.NewGuid();
    private readonly Guid _openLab = Guid.NewGuid();
    private readonly Guid _groupLab = Guid.NewGuid();
    private readonly Guid _otherLab = Guid.NewGuid();
    private readonly Guid _foreignGroupLab = Guid.NewGuid();
    private readonly Guid _oldPending = Guid.NewGuid();
    private readonly Guid _newPending = Guid.NewGuid();
    private readonly Guid _revision = Guid.NewGuid();
    private readonly Guid _accepted = Guid.NewGuid();
    private readonly string _schema = "review_queue_" + Guid.NewGuid().ToString("N");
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
        var foreignGroup = Guid.NewGuid();
        await db.ExecuteAsync(
            """
            INSERT INTO users (id, email, password, full_name, role, is_active, must_change_password, created_at, updated_at)
            VALUES (@Author, 'author@example.com', 'x', 'Автор', 1, true, false, now(), now()),
                   (@OtherTeacher, 'other@example.com', 'x', 'Другой преподаватель', 1, true, false, now(), now()),
                   (@First, 'first@example.com', 'x', 'Анна Первая', 0, true, false, now(), now()),
                   (@Second, 'second@example.com', 'x', 'Борис Второй', 0, true, false, now(), now()),
                   (@Stranger, 'stranger@example.com', 'x', 'Чужой Студент', 0, true, false, now(), now());
            INSERT INTO groups (id, name, created_at) VALUES (@Group, 'РИ-101', now()), (@ForeignGroup, 'КБ-201', now());
            INSERT INTO teacher_groups (teacher_id, group_id, added_at_utc)
            VALUES (@Author, @Group, now()), (@OtherTeacher, @Group, now()), (@OtherTeacher, @ForeignGroup, now());
            INSERT INTO user_groups (user_id, group_id) VALUES (@First, @Group), (@Second, @Group), (@Stranger, @ForeignGroup);
            INSERT INTO laboratory_works (id, title, short_description, description, narrative, goal, difficulty, block,
                                          max_points, has_flag, is_published, sort_order, create_date_utc, created_by_teacher_id)
            VALUES (@OpenLab, 'SQL Workshop', '', '', '', '', 1, 'Веб', 100, true, true, 1, now(), @Author),
                   (@GroupLab, 'Вторая работа', '', '', '', '', 1, 'Веб', 80, false, true, 2, now(), @Author),
                   (@OtherLab, 'Работа коллеги', '', '', '', '', 1, 'Веб', 50, false, true, 3, now(), @OtherTeacher),
                   (@ForeignGroupLab, 'Только для КБ', '', '', '', '', 1, 'Веб', 50, false, true, 4, now(), @Author);
            UPDATE laboratory_works SET restrict_to_groups = true WHERE id IN (@GroupLab, @ForeignGroupLab);
            INSERT INTO laboratory_groups (laboratory_work_id, group_id) VALUES (@GroupLab, @Group), (@ForeignGroupLab, @ForeignGroup);
            INSERT INTO laboratory_reports (id, student_id, laboratory_work_id, status, points, current_version_number,
                                            allow_resubmit, create_date_utc)
            VALUES (@OldPending, @First, @OpenLab, 1, NULL, 1, false, now()),
                   (@NewPending, @Second, @OpenLab, 2, NULL, 1, false, now()),
                   (@Revision, @First, @GroupLab, 3, NULL, 1, true, now()),
                   (@Accepted, @Second, @GroupLab, 4, 50, 1, false, now()),
                   (gen_random_uuid(), @First, @OtherLab, 1, NULL, 1, false, now()),
                   (gen_random_uuid(), @Stranger, @OpenLab, 1, NULL, 1, false, now());
            INSERT INTO laboratory_report_versions (id, laboratory_report_id, version_number, storage_path,
                                                    original_file_name, content_type, file_size_bytes, status, create_date_utc)
            SELECT gen_random_uuid(), r.id, 1, 'laboratory-reports/x', 'report.pdf', 'application/pdf', 10, r.status,
                   CASE r.id WHEN @OldPending THEN now() - interval '10 days'
                             WHEN @NewPending THEN now() - interval '1 day'
                             ELSE now() - interval '3 days' END
            FROM laboratory_reports r;
            INSERT INTO laboratory_flag_attempts (id, student_id, laboratory_work_id, submitted_flag_hash, submitted_flag_masked,
                                                  is_correct, create_date_utc)
            VALUES (gen_random_uuid(), @Second, @OpenLab, 'h', 'CTF{***}', true, now()),
                   (gen_random_uuid(), @First, @OpenLab, 'h', 'CTF{***}', false, now());
            """,
            new
            {
                Author = _author, OtherTeacher = _otherTeacher, First = _first, Second = _second, Stranger = _stranger,
                Group = group, ForeignGroup = foreignGroup, OpenLab = _openLab, GroupLab = _groupLab, OtherLab = _otherLab,
                ForeignGroupLab = _foreignGroupLab, OldPending = _oldPending, NewPending = _newPending, Revision = _revision,
                Accepted = _accepted,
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
    public async Task Summary_counts_only_reports_the_teacher_owns()
    {
        var own = await _repository.GetTeacherReportSummaryAsync(new GetTeacherReportSummaryRequest(), _author, false, CancellationToken.None);
        Assert.Equal(2, own.Pending);
        Assert.Equal(1, own.PendingLong);
        Assert.Equal(1, own.Revision);
        Assert.Equal(1, own.Accepted);
        Assert.Equal(4, own.Total);
        Assert.Equal(5, own.LongWaitDays);
        Assert.NotNull(own.OldestPendingAtUtc);
        Assert.InRange((DateTimeOffset.UtcNow - own.OldestPendingAtUtc!.Value).TotalDays, 9.9, 10.1);

        var colleague = await _repository.GetTeacherReportSummaryAsync(new GetTeacherReportSummaryRequest(), _otherTeacher, false, CancellationToken.None);
        Assert.Equal(1, colleague.Pending);
        Assert.Equal(1, colleague.Total);

        var admin = await _repository.GetTeacherReportSummaryAsync(new GetTeacherReportSummaryRequest(), Guid.NewGuid(), true, CancellationToken.None);
        Assert.Equal(6, admin.Total);

        var filtered = await _repository.GetTeacherReportSummaryAsync(
            new GetTeacherReportSummaryRequest { LaboratoryId = _groupLab }, _author, false, CancellationToken.None);
        Assert.Equal(0, filtered.Pending);
        Assert.Null(filtered.OldestPendingAtUtc);
        Assert.Equal(2, filtered.Total);
    }

    [PostgresFact]
    public async Task Pending_queue_starts_with_the_longest_waiting_report()
    {
        var oldest = await _repository.GetTeacherReportsAsync(
            new GetTeacherReportListRequest { Pending = true, Sort = TeacherReportSort.Oldest, PageSize = 10 }, _author, false, CancellationToken.None);
        Assert.Equal(2, oldest.TotalCount);
        Assert.Equal([_oldPending, _newPending], oldest.Items.Select(x => x.ReportId));

        var newest = await _repository.GetTeacherReportsAsync(
            new GetTeacherReportListRequest { Pending = true, PageSize = 10 }, _author, false, CancellationToken.None);
        Assert.Equal([_newPending, _oldPending], newest.Items.Select(x => x.ReportId));

        // Первая страница из одной строки — самая старая работа, а не обрезанный хвост
        var firstPage = await _repository.GetTeacherReportsAsync(
            new GetTeacherReportListRequest { Pending = true, Sort = TeacherReportSort.Oldest, PageSize = 1 }, _author, false, CancellationToken.None);
        Assert.Equal(_oldPending, Assert.Single(firstPage.Items).ReportId);
    }

    [PostgresFact]
    public async Task Search_matches_the_laboratory_title_as_well_as_the_student()
    {
        var byLab = await _repository.GetTeacherReportsAsync(
            new GetTeacherReportListRequest { Search = "вторая", PageSize = 10 }, _author, false, CancellationToken.None);
        Assert.Equal(2, byLab.TotalCount);
        Assert.Equal(new[] { _revision, _accepted }.Order(), byLab.Items.Select(x => x.ReportId).Order());

        var byStudent = await _repository.GetTeacherReportsAsync(
            new GetTeacherReportListRequest { Search = "Борис", PageSize = 10 }, _author, false, CancellationToken.None);
        Assert.Equal(2, byStudent.TotalCount);
        Assert.All(byStudent.Items, item => Assert.Equal(_second, item.StudentId));
    }

    [PostgresFact]
    public async Task Matrix_shows_the_group_students_and_the_works_assigned_to_the_group()
    {
        var matrix = await _repository.GetTeacherGradebookMatrixAsync(
            new GetTeacherGradebookMatrixRequest { GroupName = "РИ-101", PageSize = 50 }, _author, false, CancellationToken.None);

        Assert.Equal([_openLab, _groupLab], matrix.Laboratories.Select(x => x.LaboratoryId));
        Assert.False(matrix.LaboratoriesTruncated);
        Assert.Equal(2, matrix.TotalCount);
        Assert.Equal([_first, _second], matrix.Items.Select(x => x.StudentId));

        var first = matrix.Items.First();
        Assert.Equal(LaboratoryReportStatus.Submitted, first.Cells.Single(c => c.LaboratoryId == _openLab).Status);
        Assert.False(first.Cells.Single(c => c.LaboratoryId == _openLab).FlagSubmitted);
        Assert.Equal(_revision, first.Cells.Single(c => c.LaboratoryId == _groupLab).ReportId);
        Assert.Equal(0, first.TotalPoints);

        var second = matrix.Items.Last();
        var accepted = second.Cells.Single(c => c.LaboratoryId == _groupLab);
        Assert.Equal(LaboratoryReportStatus.Accepted, accepted.Status);
        Assert.Equal(50, accepted.Points);
        Assert.True(second.Cells.Single(c => c.LaboratoryId == _openLab).FlagSubmitted);
        Assert.Equal(50, second.TotalPoints);
    }

    [PostgresFact]
    public async Task Matrix_hides_foreign_works_and_groups()
    {
        // Коллега в той же группе видит только свою работу
        var colleague = await _repository.GetTeacherGradebookMatrixAsync(
            new GetTeacherGradebookMatrixRequest { GroupName = "РИ-101" }, _otherTeacher, false, CancellationToken.None);
        Assert.Equal([_otherLab], colleague.Laboratories.Select(x => x.LaboratoryId));
        Assert.All(colleague.Items, row => Assert.All(row.Cells, cell => Assert.Equal(_otherLab, cell.LaboratoryId)));

        // Группа, которую автор не ведёт: ни одного студента
        var foreign = await _repository.GetTeacherGradebookMatrixAsync(
            new GetTeacherGradebookMatrixRequest { GroupName = "КБ-201" }, _author, false, CancellationToken.None);
        Assert.Equal(0, foreign.TotalCount);
        Assert.Empty(foreign.Items);

        // Поиск сужает строки, страница — тоже
        var paged = await _repository.GetTeacherGradebookMatrixAsync(
            new GetTeacherGradebookMatrixRequest { GroupName = "РИ-101", Page = 2, PageSize = 1 }, _author, false, CancellationToken.None);
        Assert.Equal(2, paged.TotalCount);
        Assert.Equal(_second, Assert.Single(paged.Items).StudentId);
    }
}
