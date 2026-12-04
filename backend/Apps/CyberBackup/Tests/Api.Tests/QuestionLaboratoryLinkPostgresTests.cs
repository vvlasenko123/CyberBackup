using Api.Tests.Support;
using Application.DTO.Questions;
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
/// Привязка вопроса к работе по идентификатору (С10, макет m15) на настоящем PostgreSQL: заполнение старых вопросов
/// по однозначному названию, проверка доступа к работе в том же SQL, что и вставка (IDOR), фильтр преподавателя,
/// состояние работы у автора вопроса и откат миграции.
/// </summary>
public sealed class QuestionLaboratoryLinkPostgresTests : IAsyncLifetime
{
    private const string MigrationId = "AddQuestionLaboratoryId_202612041201";

    private readonly Guid _student = Guid.NewGuid();
    private readonly Guid _teacher = Guid.NewGuid();
    private readonly Guid _group = Guid.NewGuid();
    private readonly Guid _otherGroup = Guid.NewGuid();
    private readonly Guid _openLab = Guid.NewGuid();
    private readonly Guid _groupLab = Guid.NewGuid();
    private readonly Guid _foreignLab = Guid.NewGuid();
    private readonly Guid _hiddenLab = Guid.NewGuid();
    private readonly Guid _copyA = Guid.NewGuid();
    private readonly Guid _copyB = Guid.NewGuid();
    private readonly Guid _oldUnique = Guid.NewGuid();
    private readonly Guid _oldAmbiguous = Guid.NewGuid();
    private readonly Guid _oldForeign = Guid.NewGuid();
    private readonly string _schema = "question_lab_" + Guid.NewGuid().ToString("N");
    private string _adminConnection = string.Empty;
    private IAsyncDbConnection _db = null!;
    private IDatabaseMigration _migration = null!;
    private QuestionRepository _repository = null!;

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
        _db = new PostgresConnection(Options.Create(new PostgresOptions { ConnectionString = connection }));

        var services = new ServiceCollection();
        services.AddInfrastructure();
        services.AddSingleton(_db);
        using var provider = services.BuildServiceProvider();
        var ordered = MigrationOrdering.Order(provider.GetServices<IDatabaseMigration>()).ToList();
        _migration = ordered.Single(x => x.Id == MigrationId);

        // Схема до миграции: старые вопросы знают только название работы
        foreach (var migration in ordered.TakeWhile(x => x.Id != MigrationId))
        {
            await migration.MigrateUp(CancellationToken.None);
        }

        await _db.ExecuteAsync(
            """
            INSERT INTO users (id, email, password, full_name, role, is_active, must_change_password, created_at, updated_at)
            VALUES (@Teacher, 'teacher@example.com', 'x', 'Преподаватель', 1, true, false, now(), now()),
                   (@Student, 'student@example.com', 'x', 'Студент', 0, true, false, now(), now());
            INSERT INTO groups (id, name, created_at) VALUES (@Group, 'РИ-101', now()), (@OtherGroup, 'КБ-201', now());
            INSERT INTO teacher_groups (teacher_id, group_id, added_at_utc) VALUES (@Teacher, @Group, now());
            INSERT INTO user_groups (user_id, group_id) VALUES (@Student, @Group);
            INSERT INTO laboratory_works (id, title, short_description, description, narrative, goal, difficulty, block,
                                          max_points, has_flag, is_published, sort_order, create_date_utc, created_by_teacher_id)
            VALUES (@OpenLab, 'SQL Workshop', '', '', '', '', 1, 'Веб', 100, true, true, 1, now(), @Teacher),
                   (@GroupLab, 'XSS Workshop', '', '', '', '', 1, 'Веб', 80, false, true, 2, now(), @Teacher),
                   (@ForeignLab, 'Только для КБ', '', '', '', '', 1, 'Веб', 50, false, true, 3, now(), @Teacher),
                   (@HiddenLab, 'Черновик', '', '', '', '', 1, 'Веб', 50, false, false, 4, now(), @Teacher),
                   (@CopyA, 'CSRF', '', '', '', '', 1, 'Веб', 50, false, true, 5, now(), @Teacher),
                   (@CopyB, 'CSRF', '', '', '', '', 1, 'Веб', 50, false, true, 6, now(), @Teacher);
            UPDATE laboratory_works SET restrict_to_groups = true WHERE id IN (@GroupLab, @ForeignLab);
            UPDATE laboratory_works SET deadline_at_utc = '2026-12-09T18:59:00Z' WHERE id = @OpenLab;
            INSERT INTO laboratory_groups (laboratory_work_id, group_id) VALUES (@GroupLab, @Group), (@ForeignLab, @OtherGroup);
            INSERT INTO questions (id, student_id, laboratory_title, description, status, created_at_utc)
            VALUES (@OldUnique, @Student, 'sql workshop', 'Старый вопрос', 0, now() - interval '2 days'),
                   (@OldAmbiguous, @Student, 'CSRF', 'Две копии', 0, now() - interval '1 day'),
                   (@OldForeign, @Student, 'Только для КБ', 'Чужая группа', 0, now());
            INSERT INTO laboratory_flag_attempts (id, student_id, laboratory_work_id, submitted_flag_hash, submitted_flag_masked,
                                                  is_correct, create_date_utc)
            VALUES (gen_random_uuid(), @Student, @OpenLab, 'h', 'CTF{***}', true, now());
            INSERT INTO laboratory_reports (id, student_id, laboratory_work_id, status, points, current_version_number,
                                            allow_resubmit, create_date_utc)
            VALUES (gen_random_uuid(), @Student, @OpenLab, 1, NULL, 1, false, now());
            """,
            new
            {
                Teacher = _teacher, Student = _student, Group = _group, OtherGroup = _otherGroup,
                OpenLab = _openLab, GroupLab = _groupLab, ForeignLab = _foreignLab, HiddenLab = _hiddenLab,
                CopyA = _copyA, CopyB = _copyB,
                OldUnique = _oldUnique, OldAmbiguous = _oldAmbiguous, OldForeign = _oldForeign
            },
            CancellationToken.None);

        await _migration.MigrateUp(CancellationToken.None);
        foreach (var migration in ordered.SkipWhile(x => x.Id != MigrationId).Skip(1))
        {
            await migration.MigrateUp(CancellationToken.None);
        }

        _repository = new QuestionRepository(_db);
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
    public async Task Old_questions_are_linked_only_when_the_title_matches_one_work_of_the_students_groups()
    {
        Assert.Equal(_openLab, await LinkOf(_oldUnique));
        Assert.Null(await LinkOf(_oldAmbiguous));
        Assert.Null(await LinkOf(_oldForeign));
    }

    [PostgresFact]
    public async Task Question_takes_the_title_from_the_work_not_from_the_client()
    {
        var created = await _repository.CreateQuestionAsync(_student,
            new CreateQuestionRequest { LaboratoryId = _groupLab, LaboratoryTitle = "Подмена", Description = "Вопрос" },
            CancellationToken.None);

        Assert.NotNull(created);
        Assert.Equal("XSS Workshop", created.LaboratoryTitle);
        Assert.Equal(_groupLab, await LinkOf(created.Id));
    }

    [PostgresFact]
    public async Task Works_of_other_groups_and_unpublished_works_cannot_be_linked()
    {
        foreach (var lab in new[] { _foreignLab, _hiddenLab, Guid.NewGuid() })
        {
            var created = await _repository.CreateQuestionAsync(_student,
                new CreateQuestionRequest { LaboratoryId = lab, Description = "Вопрос" }, CancellationToken.None);
            Assert.Null(created);
        }

        Assert.Equal(3, await _db.QueryFirstOrDefaultAsync<int>("SELECT COUNT(*)::int FROM questions;", null, CancellationToken.None));
    }

    [PostgresFact]
    public async Task Question_without_a_work_keeps_the_old_title_only_contract()
    {
        var created = await _repository.CreateQuestionAsync(_student,
            new CreateQuestionRequest { LaboratoryTitle = "Общий вопрос", Description = "Вопрос" }, CancellationToken.None);

        Assert.NotNull(created);
        Assert.Null(await LinkOf(created.Id));
        var list = await _repository.GetMyQuestionsAsync(_student, CancellationToken.None);
        Assert.Contains(list, x => x.Id == created.Id && x.LaboratoryTitle == "Общий вопрос" && x.LaboratoryId == null);
    }

    [PostgresFact]
    public async Task Teacher_sees_the_work_state_of_the_author_and_filters_by_work()
    {
        var detail = await _repository.GetQuestionDetailForTeacherAsync(_oldUnique, _teacher, false, CancellationToken.None);

        Assert.NotNull(detail);
        Assert.Equal(_openLab, detail.LaboratoryId);
        Assert.NotNull(detail.Laboratory);
        Assert.Equal("SQL Workshop", detail.Laboratory.Title);
        Assert.True(detail.Laboratory.FlagSubmitted);
        Assert.Equal(1, detail.Laboratory.ReportStatus);
        Assert.NotNull(detail.Laboratory.ReportId);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 18, 59, 0, TimeSpan.Zero), detail.Laboratory.DeadlineAtUtc);

        var filtered = await _repository.GetTeacherQuestionsAsync(
            new GetTeacherQuestionsRequest { LaboratoryId = _openLab, Page = 1, PageSize = 50 }, _teacher, false, CancellationToken.None);
        Assert.Equal(_oldUnique, Assert.Single(filtered.Items).Id);
    }

    [PostgresFact]
    public async Task Migration_rolls_back_and_applies_again()
    {
        await _migration.MigrateDown(CancellationToken.None);
        Assert.False(await _db.QueryFirstOrDefaultAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'questions' AND column_name = 'laboratory_id');",
            null, CancellationToken.None));

        await _migration.MigrateUp(CancellationToken.None);
        Assert.Equal(_openLab, await LinkOf(_oldUnique));
    }

    private Task<Guid?> LinkOf(Guid question) => _db.QueryFirstOrDefaultAsync<Guid?>(
        "SELECT laboratory_id FROM questions WHERE id = @Id;", new { Id = question }, CancellationToken.None);
}
