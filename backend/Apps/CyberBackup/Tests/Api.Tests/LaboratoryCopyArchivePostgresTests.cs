using Api.Tests.Support;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Api;
using Api.Controllers;
using Api.Extensions;
using Api.Services.Laboratories;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Groups.Contracts;
using Application.Abstractions.Services.Laboratories;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.Abstractions.Services.Posts.Contracts;
using Application.DTO.Auth;
using Application.DTO.Calendar;
using Dapper;
using Domain.Repositories;
using Infrastructure;
using Infrastructure.Auth.Options;
using Infrastructure.Auth.Services;
using Infrastructure.Core.Controllers;
using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Connection.Partial;
using Infrastructure.Database.Migrations;
using Infrastructure.Database.Migrations.Contracts;
using Infrastructure.Database.Options;
using Infrastructure.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moq;
using Npgsql;
using Security.Host.Cors;
using Security.Host.Cors.Options;
using Xunit;

namespace Api.Tests;

/// <summary>
/// Перенос работ в новый период и архив (CB-21) через настоящий HTTP-конвейер, JWT, сервисы и SQL на PostgreSQL:
/// схема — настоящие миграции в отдельной схеме БД. Автор ведёт группы прошлого (Old) и нового (New) периода,
/// у второго преподавателя своя группа и своя работа
/// </summary>
public sealed class LaboratoryCopyArchivePostgresTests : IAsyncLifetime
{
    private const string StaticFlag = "NEO{static-flag}";

    private static readonly JwtOptions JwtSettings = new()
    {
        Issuer = "copy-tests",
        Audience = "copy-tests",
        SigningKey = "laboratory-copy-tests-signing-key-at-least-32-bytes"
    };

    private static readonly PersonalFlagOptions Keys = new()
    {
        StandKeySecret = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=",
        SecretEncryptionKey = "ICEiIyQlJicoKSorLC0uLzAxMjM0NTY3ODk6Ozw9Pj8="
    };

    private readonly Guid _author = Guid.NewGuid();
    private readonly Guid _otherTeacher = Guid.NewGuid();
    private readonly Guid _admin = Guid.NewGuid();
    private readonly Guid _oldStudent = Guid.NewGuid();
    private readonly Guid _newStudent = Guid.NewGuid();
    private readonly Guid _oldGroup = Guid.NewGuid();
    private readonly Guid _newGroup = Guid.NewGuid();
    private readonly Guid _foreignGroup = Guid.NewGuid();
    private readonly string _schema = "lab_copy_" + Guid.NewGuid().ToString("N");
    private readonly PersonalFlagService _personalFlags = new(Options.Create(Keys));
    private readonly List<Guid> _pushed = [];
    private string _adminConnection = string.Empty;
    private IAsyncDbConnection _db = null!;
    private IHost? _host;
    private HttpClient _client = null!;
    private Guid _personalLab;
    private Guid _staticLab;
    private Guid _foreignLab;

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
        using (var provider = services.BuildServiceProvider())
        {
            foreach (var migration in MigrationOrdering.Order(provider.GetServices<IDatabaseMigration>()))
            {
                await migration.MigrateUp(CancellationToken.None);
            }
        }

        await _db.ExecuteAsync(
            """
            INSERT INTO users (id, email, password, full_name, role, is_active, must_change_password, created_at, updated_at)
            VALUES (@Author, 'author@example.com', 'x', 'Автор', 1, true, false, now(), now()),
                   (@Other, 'other@example.com', 'x', 'Другой преподаватель', 1, true, false, now(), now()),
                   (@Admin, 'admin@example.com', 'x', 'Администратор', 2, true, false, now(), now()),
                   (@OldStudent, 'old@example.com', 'x', 'Студент прошлого года', 0, true, false, now(), now()),
                   (@NewStudent, 'new@example.com', 'x', 'Студент нового года', 0, true, false, now(), now());
            INSERT INTO groups (id, name, created_at)
            VALUES (@OldGroup, 'РИ-2025', now()), (@NewGroup, 'РИ-2026', now()), (@ForeignGroup, 'ФИ-1', now());
            INSERT INTO teacher_groups (teacher_id, group_id, added_at_utc)
            VALUES (@Author, @OldGroup, now()), (@Author, @NewGroup, now()), (@Other, @ForeignGroup, now());
            INSERT INTO user_groups (user_id, group_id) VALUES (@OldStudent, @OldGroup), (@NewStudent, @NewGroup);
            """,
            new
            {
                Author = _author, Other = _otherTeacher, Admin = _admin, OldStudent = _oldStudent, NewStudent = _newStudent,
                OldGroup = _oldGroup, NewGroup = _newGroup, ForeignGroup = _foreignGroup
            },
            CancellationToken.None);

        StartHost();

        _personalLab = await CreateLab(_author, "teacher", new
        {
            Title = "SQL-инъекции",
            ShortDescription = "Кратко",
            Description = "Условие работы",
            Narrative = "Легенда",
            Goal = "Найти флаг",
            EnvironmentUrl = "https://stand.example.test",
            Credentials = "guest/guest",
            Difficulty = 2,
            Block = "Веб",
            MaxPoints = 20,
            HasFlag = true,
            FlagMode = 1,
            FlagTemplate = "CTF{%s}",
            IsPublished = true,
            SortOrder = 3,
            GroupIds = new[] { _oldGroup },
            Hints = new[]
            {
                new { OrderNumber = 1, Title = (string?)"Первая", Text = "Посмотрите форму входа", PenaltyPoints = 2 },
                new { OrderNumber = 2, Title = (string?)null, Text = "Кавычка", PenaltyPoints = 5 }
            }
        });
        _staticLab = await CreateLab(_author, "teacher", new
        {
            Title = "Сканирование",
            Description = "Найдите открытые порты",
            Difficulty = 1,
            Block = "Веб",
            MaxPoints = 10,
            HasFlag = true,
            ExpectedFlag = StaticFlag,
            IsPublished = true,
            SortOrder = 1
        });
        _foreignLab = await CreateLab(_otherTeacher, "teacher", new
        {
            Title = "Чужая работа",
            Description = "Условие",
            Difficulty = 1,
            Block = "Веб",
            MaxPoints = 10,
            IsPublished = true
        });

        // Прошлый период: срок прошёл, студент сдал флаг, открыл подсказку и получил оценку за отчёт
        await _db.ExecuteAsync(
            "UPDATE laboratory_works SET deadline_at_utc = now() - interval '200 days' WHERE id = @Id;",
            new { Id = _personalLab }, CancellationToken.None);
        using (var flag = await SubmitFlag(_oldStudent, _personalLab, await OwnFlag(_personalLab, _oldStudent)))
        {
            Assert.True((await Json(flag)).GetProperty("isCorrect").GetBoolean());
        }

        using (var hint = await Send(HttpMethod.Post,
                   $"/public/api/v1/laboratories/{_personalLab}/hints/{await HintId(_personalLab, 1)}/open", _oldStudent, "student"))
        {
            Assert.Equal(HttpStatusCode.OK, hint.StatusCode);
        }

        await _db.ExecuteAsync(
            """
            WITH report AS (
                INSERT INTO laboratory_reports (id, student_id, laboratory_work_id, status, current_version_number, points,
                                                teacher_comment, allow_resubmit, create_date_utc)
                VALUES (gen_random_uuid(), @Student, @Lab, 4, 1, 17, 'Отлично', false, now())
                RETURNING id
            )
            INSERT INTO laboratory_report_versions (id, laboratory_report_id, version_number, storage_path, original_file_name,
                                                    content_type, file_size_bytes, status, points, create_date_utc)
            SELECT gen_random_uuid(), id, 1, 'laboratory-reports/x', 'report.pdf', 'application/pdf', 10, 4, 17, now() FROM report;
            """,
            new { Student = _oldStudent, Lab = _personalLab }, CancellationToken.None);
        _pushed.Clear();
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        _host?.Dispose();

        if (string.IsNullOrWhiteSpace(_adminConnection))
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(_adminConnection);
        await admin.ExecuteAsync($"DROP SCHEMA IF EXISTS {_schema} CASCADE");
    }

    [PostgresFact]
    public async Task Copy_carries_condition_hints_stand_and_flag_settings_but_no_student_history()
    {
        using var response = await Copy(_author, "teacher", _personalLab, new { GroupIds = new[] { _newGroup }, ShiftDays = 400 });
        var body = await Json(response);
        var copyId = body.GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("SQL-инъекции (копия)", body.GetProperty("title").GetString());
        Assert.False(body.GetProperty("isPublished").GetBoolean());

        using var details = await Send(HttpMethod.Get, $"/public/api/v1/teacher/laboratories/{copyId}", _author, "teacher");
        var copy = await Json(details);
        Assert.Equal("Условие работы", copy.GetProperty("description").GetString());
        Assert.Equal("Легенда", copy.GetProperty("narrative").GetString());
        Assert.Equal("Найти флаг", copy.GetProperty("goal").GetString());
        Assert.Equal("Кратко", copy.GetProperty("shortDescription").GetString());
        Assert.Equal("https://stand.example.test", copy.GetProperty("environmentUrl").GetString());
        Assert.Equal("guest/guest", copy.GetProperty("credentials").GetString());
        Assert.Equal("Веб", copy.GetProperty("block").GetString());
        Assert.Equal(2, copy.GetProperty("difficulty").GetInt32());
        Assert.Equal(20, copy.GetProperty("maxPoints").GetInt32());
        Assert.Equal(3, copy.GetProperty("sortOrder").GetInt32());
        Assert.Equal(1, copy.GetProperty("flagMode").GetInt32());
        Assert.Equal("CTF{%s}", copy.GetProperty("flagTemplate").GetString());
        Assert.True(copy.GetProperty("hasFlagSecret").GetBoolean());
        Assert.True(copy.GetProperty("restrictToGroups").GetBoolean());
        Assert.Equal([_newGroup], copy.GetProperty("groupIds").EnumerateArray().Select(x => x.GetGuid()));
        Assert.Equal(_personalLab, copy.GetProperty("sourceLaboratoryId").GetGuid());
        Assert.Equal("SQL-инъекции", copy.GetProperty("sourceLaboratoryTitle").GetString());
        Assert.Equal(JsonValueKind.Null, copy.GetProperty("archivedAtUtc").ValueKind);
        var hints = copy.GetProperty("hints").EnumerateArray().ToList();
        Assert.Equal([(1, "Посмотрите форму входа", 2), (2, "Кавычка", 5)],
            hints.Select(h => (h.GetProperty("orderNumber").GetInt32(), h.GetProperty("text").GetString(), h.GetProperty("penaltyPoints").GetInt32())));
        Assert.DoesNotContain(await HintId(_personalLab, 1), hints.Select(h => h.GetProperty("id").GetGuid()));

        // Срок сдвинут от срока источника, история студентов не перенесена
        var deadlines = await _db.QueryAsync<(DateTime Source, DateTime Copy)>(
            "SELECT s.deadline_at_utc, c.deadline_at_utc FROM laboratory_works c JOIN laboratory_works s ON s.id = c.source_laboratory_id WHERE c.id = @Id",
            new { Id = copyId }, CancellationToken.None);
        var (sourceDeadline, copyDeadline) = Assert.Single(deadlines);
        Assert.Equal(sourceDeadline.AddDays(400), copyDeadline, TimeSpan.FromSeconds(1));
        Assert.Equal(0, await CountFor(copyId, "laboratory_reports"));
        Assert.Equal(0, await CountFor(copyId, "laboratory_flag_attempts"));
        Assert.Equal(0, await CountFor(copyId, "student_laboratory_hints"));
        Assert.Equal(0, await CountFor(copyId, "laboratory_progress"));
        Assert.Equal(1, await CountFor(_personalLab, "laboratory_reports"));

        // Общий флаг переносится тем же хэшем
        using var staticCopy = await Copy(_author, "teacher", _staticLab, new { Title = "Сканирование 2026", Publish = true });
        var staticId = (await Json(staticCopy)).GetProperty("id").GetGuid();
        var hashes = (await _db.QueryAsync<string>(
            "SELECT expected_flag_hash FROM laboratory_works WHERE id = ANY(@Ids)",
            new { Ids = new[] { _staticLab, staticId } }, CancellationToken.None)).Distinct();
        Assert.Single(hashes);
        using var accepted = await SubmitFlag(_newStudent, staticId, StaticFlag);
        Assert.True((await Json(accepted)).GetProperty("isCorrect").GetBoolean());
    }

    [PostgresFact]
    public async Task New_secret_rejects_last_year_flags_and_keep_mode_preserves_the_secret()
    {
        var lastYearFlag = await OwnFlag(_personalLab, _oldStudent);
        var sourceSecret = await SecretOf(_personalLab);

        using var fresh = await Copy(_author, "teacher", _personalLab,
            new { GroupIds = new[] { _oldGroup, _newGroup }, ShiftDays = 400, Publish = true });
        var freshId = (await Json(fresh)).GetProperty("id").GetGuid();
        var freshSecret = await SecretOf(freshId);
        Assert.NotEqual(sourceSecret, freshSecret);

        // Флаг прошлого года и флаг, посчитанный старым секретом под новый ключ стенда, не подходят
        using (var old = await SubmitFlag(_oldStudent, freshId, lastYearFlag))
        {
            Assert.False((await Json(old)).GetProperty("isCorrect").GetBoolean());
        }

        var oldSecretNewKey = PersonalFlagFormula.ExpectedFlag("CTF{%s}", sourceSecret, _personalFlags.StandKey(freshId, _oldStudent));
        using (var stale = await SubmitFlag(_oldStudent, freshId, oldSecretNewKey))
        {
            Assert.False((await Json(stale)).GetProperty("isCorrect").GetBoolean());
        }

        using (var own = await SubmitFlag(_newStudent, freshId, await OwnFlag(freshId, _newStudent)))
        {
            Assert.True((await Json(own)).GetProperty("isCorrect").GetBoolean());
        }

        using var kept = await Copy(_author, "teacher", _personalLab, new { FlagSecret = 1, PeriodLabel = "2026/27" });
        var keptBody = await Json(kept);
        Assert.Equal("SQL-инъекции (2026/27)", keptBody.GetProperty("title").GetString());
        Assert.Equal(sourceSecret, await SecretOf(keptBody.GetProperty("id").GetGuid()));
    }

    [PostgresFact]
    public async Task Published_copy_notifies_students_of_the_new_groups_only()
    {
        using var response = await Copy(_author, "teacher", _staticLab,
            new { GroupIds = new[] { _newGroup }, Publish = true, DeadlineAtUtc = DateTimeOffset.UtcNow.AddDays(30) });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([_newStudent], _pushed);
        var stored = await _db.QueryAsync<string>(
            "SELECT message FROM notifications WHERE user_id = @Id AND title = 'Новое задание'",
            new { Id = _newStudent }, CancellationToken.None);
        Assert.Contains(stored, x => x.Contains("Сканирование (копия)"));
        using var list = await Send(HttpMethod.Get, "/public/api/v1/laboratories", _newStudent, "student");
        Assert.Contains("Сканирование (копия)", await list.Content.ReadAsStringAsync());
    }

    [PostgresFact]
    public async Task Deadline_and_group_rules_are_validated()
    {
        var future = DateTimeOffset.UtcNow.AddDays(10);
        using var explicitDeadline = await Copy(_author, "teacher", _personalLab, new { DeadlineAtUtc = future });
        var created = await Json(explicitDeadline);
        Assert.Equal(future, created.GetProperty("deadlineAtUtc").GetDateTimeOffset(), TimeSpan.FromSeconds(1));

        using var noDeadline = await Copy(_author, "teacher", _personalLab, new { });
        Assert.Equal(JsonValueKind.Null, (await Json(noDeadline)).GetProperty("deadlineAtUtc").ValueKind);

        await AssertError(await Copy(_author, "teacher", _personalLab, new { ShiftDays = 30 }),
            HttpStatusCode.BadRequest, "laboratory_copy.deadline_past");
        await AssertError(await Copy(_author, "teacher", _personalLab, new { DeadlineAtUtc = DateTimeOffset.UtcNow.AddDays(-1) }),
            HttpStatusCode.BadRequest, "laboratory_copy.deadline_past");
        await AssertError(await Copy(_author, "teacher", _personalLab, new { DeadlineAtUtc = future, ShiftDays = 3 }),
            HttpStatusCode.BadRequest, "laboratory_copy.deadline_conflict");
        await AssertError(await Copy(_author, "teacher", _personalLab, new { ShiftDays = 4000 }),
            HttpStatusCode.BadRequest, "laboratory_copy.shift_invalid");
        await AssertError(await Copy(_author, "teacher", _personalLab, new { FlagSecret = 7 }),
            HttpStatusCode.BadRequest, "laboratory_copy.flag_secret_invalid");
        await AssertError(await Copy(_author, "teacher", _personalLab, new { PeriodLabel = new string('x', 51) }),
            HttpStatusCode.BadRequest, "laboratory_copy.period_label_invalid");
        await AssertError(await Copy(_author, "teacher", _personalLab, new { Title = new string('x', 256) }),
            HttpStatusCode.BadRequest, "laboratory.title_too_long");
        await AssertError(await Copy(_author, "teacher", _personalLab, new { GroupIds = new[] { _foreignGroup } }),
            HttpStatusCode.Forbidden, "laboratory.groups_forbidden");

        Assert.Equal(2, await CopiesOf(_personalLab));
    }

    [PostgresFact]
    public async Task Only_author_and_admin_can_copy_archive_and_delete()
    {
        var path = $"/public/api/v1/teacher/laboratories/{_personalLab}";

        await AssertError(await Copy(_otherTeacher, "teacher", _personalLab, new { }), HttpStatusCode.NotFound, "laboratory.not_found");
        await AssertError(await Send(HttpMethod.Post, $"{path}/archive", _otherTeacher, "teacher"), HttpStatusCode.NotFound, "laboratory.not_found");
        await AssertError(await Send(HttpMethod.Post, $"{path}/unarchive", _otherTeacher, "teacher"), HttpStatusCode.NotFound, "laboratory.not_found");
        await AssertError(await Send(HttpMethod.Delete, path, _otherTeacher, "teacher"), HttpStatusCode.NotFound, "laboratory.not_found");
        using (var student = await Copy(_oldStudent, "student", _personalLab, new { }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, student.StatusCode);
        }

        using (var anonymous = await _client.PostAsJsonAsync($"{path}/copy", new { }))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }

        // Администратор копирует чужую работу: копия остаётся у автора, чтобы он вёл её в новом периоде
        using var admin = await Copy(_admin, "admin", _foreignLab, new { GroupIds = new[] { _foreignGroup } });
        Assert.Equal(HttpStatusCode.OK, admin.StatusCode);
        var owner = await _db.QueryFirstOrDefaultAsync<Guid>(
            "SELECT created_by_teacher_id FROM laboratory_works WHERE id = @Id",
            new { Id = (await Json(admin)).GetProperty("id").GetGuid() }, CancellationToken.None);
        Assert.Equal(_otherTeacher, owner);
        Assert.Equal(0, await CopiesOf(_personalLab));
    }

    [PostgresFact]
    public async Task Same_idempotency_key_returns_the_same_copy_even_in_parallel()
    {
        const string key = "copy-2026-key";
        var body = new { GroupIds = new[] { _newGroup } };

        using var first = await Copy(_author, "teacher", _personalLab, body, key);
        using var again = await Copy(_author, "teacher", _personalLab, body, key);
        Assert.Equal((await Json(first)).GetProperty("id").GetGuid(), (await Json(again)).GetProperty("id").GetGuid());
        Assert.Equal(1, await CopiesOf(_personalLab));

        await AssertError(await Copy(_author, "teacher", _personalLab, new { Publish = true }, key),
            HttpStatusCode.Conflict, "request.idempotency_key_reused");
        await AssertError(await Copy(_author, "teacher", _personalLab, body, "bad key!"),
            HttpStatusCode.BadRequest, "request.idempotency_key_invalid");

        var parallel = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(_ => Copy(_author, "teacher", _staticLab, body, "parallel-key")));
        var ids = new HashSet<Guid>();
        foreach (var response in parallel)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            ids.Add((await Json(response)).GetProperty("id").GetGuid());
            response.Dispose();
        }

        Assert.Single(ids);
        Assert.Equal(1, await CopiesOf(_staticLab));

        // Ключ личный: у другого пользователя тот же ключ — новая операция
        using var admin = await Copy(_admin, "admin", _staticLab, body, "parallel-key");
        Assert.NotEqual(ids.Single(), (await Json(admin)).GetProperty("id").GetGuid());
    }

    [PostgresFact]
    public async Task Bulk_copy_reports_copied_and_failed_works_and_writes_only_successful_ones()
    {
        // Все работы блока одной операцией
        using var block = await Send(HttpMethod.Post, "/public/api/v1/teacher/laboratories/copy", _author, "teacher",
            new { Block = "Веб", ShiftDays = 400, PeriodLabel = "2026" });
        var blockBody = await Json(block);
        Assert.Equal(HttpStatusCode.OK, block.StatusCode);
        Assert.Equal(2, blockBody.GetProperty("copied").GetInt32());
        Assert.Equal(0, blockBody.GetProperty("failed").GetInt32());
        Assert.Equal(["Сканирование (2026)", "SQL-инъекции (2026)"],
            blockBody.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("title").GetString()));

        // Список: чужая, несуществующая и работа с прошедшим сроком — в отчёте, остальное записано
        var missing = Guid.NewGuid();
        using var response = await Send(HttpMethod.Post, "/public/api/v1/teacher/laboratories/copy", _author, "teacher", new
        {
            LaboratoryIds = new[] { _personalLab, _staticLab, _foreignLab, missing },
            GroupIds = new[] { _newGroup },
            ShiftDays = 30
        });
        var body = await Json(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, body.GetProperty("copied").GetInt32());
        Assert.Equal(3, body.GetProperty("failed").GetInt32());
        var items = body.GetProperty("items").EnumerateArray()
            .ToDictionary(x => x.GetProperty("sourceLaboratoryId").GetGuid());
        Assert.True(items[_staticLab].GetProperty("isCopied").GetBoolean());
        Assert.Equal("laboratory_copy.deadline_past", items[_personalLab].GetProperty("errorCode").GetString());
        Assert.Equal("laboratory.not_found", items[_foreignLab].GetProperty("errorCode").GetString());
        Assert.Equal(JsonValueKind.Null, items[_foreignLab].GetProperty("sourceTitle").ValueKind);
        Assert.Equal("laboratory.not_found", items[missing].GetProperty("errorCode").GetString());
        Assert.Equal(1, await CopiesOf(_personalLab));
        Assert.Equal(0, await CopiesOf(_foreignLab));
        Assert.Equal(2, await CopiesOf(_staticLab));

        await AssertError(await Send(HttpMethod.Post, "/public/api/v1/teacher/laboratories/copy", _author, "teacher",
            new { LaboratoryIds = new[] { _staticLab }, Block = "Веб" }), HttpStatusCode.BadRequest, "laboratory_copy.selection_invalid");
        await AssertError(await Send(HttpMethod.Post, "/public/api/v1/teacher/laboratories/copy", _author, "teacher",
            new { LaboratoryIds = Enumerable.Range(0, 101).Select(_ => Guid.NewGuid()).ToArray() }), HttpStatusCode.BadRequest, "laboratory_copy.selection_invalid");
        await AssertError(await Send(HttpMethod.Post, "/public/api/v1/teacher/laboratories/copy", _author, "teacher",
            new { Block = "Нет такого" }), HttpStatusCode.BadRequest, "laboratory_copy.selection_invalid");
        await AssertError(await Send(HttpMethod.Post, "/public/api/v1/teacher/laboratories/copy", _author, "teacher",
            new { }), HttpStatusCode.BadRequest, "laboratory_copy.selection_invalid");
    }

    [PostgresFact]
    public async Task Archive_hides_work_from_students_but_keeps_reports_grades_and_gradebook()
    {
        var path = $"/public/api/v1/teacher/laboratories/{_personalLab}";
        using var archive = await Send(HttpMethod.Post, $"{path}/archive", _author, "teacher");
        Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        Assert.True((await Json(archive)).GetProperty("isArchived").GetBoolean());

        using (var list = await Send(HttpMethod.Get, "/public/api/v1/laboratories", _oldStudent, "student"))
        {
            Assert.DoesNotContain(_personalLab.ToString(), await list.Content.ReadAsStringAsync());
        }

        await AssertError(await Send(HttpMethod.Get, $"/public/api/v1/laboratories/{_personalLab}", _oldStudent, "student"),
            HttpStatusCode.NotFound, "laboratory.not_found");
        await AssertError(await SubmitFlag(_oldStudent, _personalLab, "CTF{x}"), HttpStatusCode.NotFound, "laboratory.not_found");

        // Преподаватель видит отчёт и оценку, студент — свою оценку в ведомости
        using (var reports = await Send(HttpMethod.Get, "/public/api/v1/teacher/reports", _author, "teacher"))
        {
            Assert.Contains(_personalLab.ToString(), await reports.Content.ReadAsStringAsync());
        }

        using (var gradebook = await Send(HttpMethod.Get, "/public/api/v1/gradebook/my", _oldStudent, "student"))
        {
            var lab = (await Json(gradebook)).GetProperty("laboratories").EnumerateArray()
                .Single(x => x.GetProperty("laboratoryId").GetGuid() == _personalLab);
            Assert.Equal(17, lab.GetProperty("points").GetInt32());
        }

        using (var active = await Send(HttpMethod.Get, "/public/api/v1/teacher/laboratories", _author, "teacher"))
        using (var archived = await Send(HttpMethod.Get, "/public/api/v1/teacher/laboratories?archived=true", _author, "teacher"))
        {
            Assert.DoesNotContain(_personalLab.ToString(), await active.Content.ReadAsStringAsync());
            var item = Assert.Single((await Json(archived)).GetProperty("items").EnumerateArray());
            Assert.Equal(_personalLab, item.GetProperty("id").GetGuid());
            Assert.NotEqual(JsonValueKind.Null, item.GetProperty("archivedAtUtc").ValueKind);
        }

        // Архивную работу нельзя менять, но можно перенести в новый период
        await AssertError(await Send(HttpMethod.Put, path, _author, "teacher", new
        {
            Title = "Правка", Description = "Условие", Difficulty = 1, Block = "Веб", MaxPoints = 5
        }), HttpStatusCode.Conflict, "laboratory.archived");
        using (var copy = await Copy(_author, "teacher", _personalLab, new { ShiftDays = 400 }))
        {
            Assert.Equal(HttpStatusCode.OK, copy.StatusCode);
        }

        using var unarchive = await Send(HttpMethod.Post, $"{path}/unarchive", _author, "teacher");
        Assert.False((await Json(unarchive)).GetProperty("isArchived").GetBoolean());
        using var back = await Send(HttpMethod.Get, $"/public/api/v1/laboratories/{_personalLab}", _oldStudent, "student");
        Assert.Equal(HttpStatusCode.OK, back.StatusCode);
    }

    [PostgresFact]
    public async Task Student_list_shows_the_deadline_and_whether_the_flag_was_submitted()
    {
        // CB-23: мобильный список показывает срок и «Флаг сдан» без запроса карточки каждой работы
        foreach (var path in new[] { "/public/api/v1/laboratories", "/public/api/v1/laboratories?status=3" })
        {
            using var list = await Send(HttpMethod.Get, path, _oldStudent, "student");
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            var items = (await Json(list)).GetProperty("items").EnumerateArray().ToList();
            var personal = items.Single(x => x.GetProperty("id").GetGuid() == _personalLab);
            Assert.True(personal.GetProperty("flagSubmitted").GetBoolean());
            Assert.True(personal.GetProperty("deadlineAtUtc").GetDateTimeOffset() < DateTimeOffset.UtcNow.AddDays(-199));
        }

        using var all = await Send(HttpMethod.Get, "/public/api/v1/laboratories", _oldStudent, "student");
        var scan = (await Json(all)).GetProperty("items").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == _staticLab);
        Assert.False(scan.GetProperty("flagSubmitted").GetBoolean());
        Assert.Equal(JsonValueKind.Null, scan.GetProperty("deadlineAtUtc").ValueKind);
        Assert.Equal(0, scan.GetProperty("status").GetInt32());
    }

    [PostgresFact]
    public async Task Delete_archives_a_work_with_student_data_and_removes_an_unused_one()
    {
        using var withData = await Send(HttpMethod.Delete, $"/public/api/v1/teacher/laboratories/{_personalLab}", _author, "teacher");
        var withDataBody = await Json(withData);
        Assert.Equal("archived", withDataBody.GetProperty("result").GetString());
        Assert.NotEqual(JsonValueKind.Null, withDataBody.GetProperty("archivedAtUtc").ValueKind);
        Assert.Equal(1, await CountFor(_personalLab, "laboratory_reports"));
        Assert.Equal(1, await CountFor(_personalLab, "laboratory_flag_attempts"));

        // Одной неверной попытки флага достаточно, чтобы работа ушла в архив
        using (var attempt = await SubmitFlag(_newStudent, _staticLab, "NEO{wrong}"))
        {
            Assert.False((await Json(attempt)).GetProperty("isCorrect").GetBoolean());
        }

        using (var staticRemoved = await Send(HttpMethod.Delete, $"/public/api/v1/teacher/laboratories/{_staticLab}", _author, "teacher"))
        {
            Assert.Equal("archived", (await Json(staticRemoved)).GetProperty("result").GetString());
        }

        var unused = await CreateLab(_author, "teacher", new
        {
            Title = "Черновик", Description = "Условие", Difficulty = 1, Block = "Веб", MaxPoints = 5
        });
        using var removed = await Send(HttpMethod.Delete, $"/public/api/v1/teacher/laboratories/{unused}", _author, "teacher");
        Assert.Equal("deleted", (await Json(removed)).GetProperty("result").GetString());
        await AssertError(await Send(HttpMethod.Delete, $"/public/api/v1/teacher/laboratories/{unused}", _author, "teacher"),
            HttpStatusCode.NotFound, "laboratory.not_found");
        using var archivedList = await Send(HttpMethod.Get, "/public/api/v1/teacher/laboratories?archived=true", _author, "teacher");
        var listed = await archivedList.Content.ReadAsStringAsync();
        Assert.Contains(_personalLab.ToString(), listed);
        Assert.DoesNotContain(unused.ToString(), listed);
    }

    [PostgresFact]
    public async Task Migration_is_rerunnable_and_list_queries_use_the_new_indexes()
    {
        var services = new ServiceCollection();
        services.AddInfrastructure();
        services.AddSingleton(_db);
        await using var provider = services.BuildServiceProvider();
        var migration = provider.GetServices<IDatabaseMigration>().Single(x => x.Id == "AddLaboratoryCopyAndArchive_202612022101");

        await migration.MigrateUp(CancellationToken.None);
        var indexes = (await _db.QueryAsync<string>(
            "SELECT indexname FROM pg_indexes WHERE schemaname = current_schema()", null, CancellationToken.None)).ToHashSet();
        Assert.Superset(
            new HashSet<string>
            {
                "ix_laboratory_works_active_teacher_order", "ix_laboratory_works_active_order",
                "ix_laboratory_works_archived_teacher", "ix_laboratory_works_source_laboratory_id",
                "ix_laboratory_flag_attempts_laboratory_work_id", "ix_student_laboratory_hints_laboratory_work_id",
                "ix_user_groups_group_id_user_id", "ix_laboratory_copy_operations_created_at_utc"
            },
            indexes);

        await using (var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(_adminConnection) { SearchPath = _schema }.ConnectionString))
        {
            await connection.OpenAsync();
            await connection.ExecuteAsync("ANALYZE; SET enable_seqscan = off;");
            async Task<string> Plan(string sql, object param) =>
                string.Join('\n', await connection.QueryAsync<string>("EXPLAIN " + sql, param));

            Assert.Contains("ix_laboratory_works_active_teacher_order", await Plan(
                "SELECT id FROM laboratory_works WHERE delete_date_utc IS NULL AND archived_at_utc IS NULL AND created_by_teacher_id = @T ORDER BY sort_order, title",
                new { T = _author }));
            Assert.Contains("ix_laboratory_works_archived_teacher", await Plan(
                "SELECT id FROM laboratory_works WHERE delete_date_utc IS NULL AND archived_at_utc IS NOT NULL AND created_by_teacher_id = @T ORDER BY archived_at_utc DESC",
                new { T = _author }));
            Assert.Contains("ix_laboratory_works_active_order", await Plan(
                "SELECT id FROM laboratory_works WHERE is_published AND delete_date_utc IS NULL AND archived_at_utc IS NULL ORDER BY sort_order, title",
                new { }));
            Assert.Contains("ix_laboratory_flag_attempts_laboratory_work_id", await Plan(
                "SELECT 1 FROM laboratory_flag_attempts WHERE laboratory_work_id = @L LIMIT 1", new { L = _personalLab }));
            Assert.Contains("ix_student_laboratory_hints_laboratory_work_id", await Plan(
                "SELECT 1 FROM student_laboratory_hints WHERE laboratory_work_id = @L LIMIT 1", new { L = _personalLab }));
        }

        await migration.MigrateDown(CancellationToken.None);
        Assert.Equal(0, await _db.QueryFirstOrDefaultAsync<int>(
            "SELECT COUNT(*)::int FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'laboratory_works' AND column_name IN ('archived_at_utc', 'source_laboratory_id')",
            null, CancellationToken.None));
        Assert.Equal(3, await _db.QueryFirstOrDefaultAsync<int>("SELECT COUNT(*)::int FROM laboratory_works", null, CancellationToken.None));
        await migration.MigrateUp(CancellationToken.None);
        await migration.MigrateUp(CancellationToken.None);

        var selfSource = await Assert.ThrowsAsync<PostgresException>(() => _db.ExecuteAsync(
            "UPDATE laboratory_works SET source_laboratory_id = id WHERE id = @Id", new { Id = _staticLab }, CancellationToken.None));
        Assert.Equal(PostgresErrorCodes.CheckViolation, selfSource.SqlState);
    }

    private void StartHost()
    {
        var push = new Mock<INotificationPushService>();
        push.Setup(x => x.SendToUserAsync(It.IsAny<Guid>(), It.IsAny<NotificationMessageDto>(), It.IsAny<CancellationToken>()))
            .Callback((Guid user, NotificationMessageDto _, CancellationToken _) =>
            {
                lock (_pushed)
                {
                    _pushed.Add(user);
                }
            })
            .Returns(Task.CompletedTask);

        _host = new HostBuilder().ConfigureWebHost(web => web
            .UseTestServer()
            .UseEnvironment("Testing")
            .ConfigureServices(services =>
            {
                services.AddCyberControllers();
                services.AddControllers().AddApplicationPart(typeof(TeacherLaboratoriesController).Assembly);
                services.AddCyberDefaultCors();
                services.AddSingleton<IOptions<CyberCorsOptions>>(
                    Options.Create(new CyberCorsOptions { Origins = ["http://localhost"] }));
                services.AddHealthChecks();
                services.AddSignalR();
                services.AddHttpContextAccessor();
                services.AddSingleton<IOptions<JwtOptions>>(Options.Create(JwtSettings));
                services.AddCyberJwtAuthentication();
                services.AddScoped<IJwtService, JwtService>();
                services.AddSingleton(_db);
                services.AddScoped<ILaboratoryRepository, LaboratoryRepository>();
                services.AddScoped<ILaboratoryLifecycleRepository, LaboratoryLifecycleRepository>();
                services.AddScoped<IGroupRepository, GroupRepository>();
                services.AddScoped<INotificationRepository, NotificationRepository>();
                services.AddSingleton(Mock.Of<ILaboratoryReportFileStorage>());
                services.AddSingleton(push.Object);
                services.AddSingleton(Mock.Of<IPostRepository>());
                services.AddSingleton<ILaboratoryFlagHashService, LaboratoryFlagHashService>();
                services.AddSingleton<IPersonalFlagService>(_personalFlags);
                services.AddScoped<LaboratoryFlagVerifier>();
                services.AddScoped<PersonalLaboratoryFlagVerifier>();
                services.AddScoped<ILaboratoryFlagVerifier, LaboratoryFlagModeVerifier>();
                services.AddSingleton(TimeProvider.System);
                services.AddSingleton<IOptions<FlagAttemptOptions>>(Options.Create(new FlagAttemptOptions()));
                services.AddSingleton<IFlagAttemptLimiter, FlagAttemptLimiter>();
                services.AddScoped<ILaboratoryReportUploadRequestFactory, LaboratoryReportUploadRequestFactory>();
                services.AddScoped<ILaboratoryService, LaboratoryService>();
                services.AddScoped<ILaboratoryLifecycleService, LaboratoryLifecycleService>();
            })
            .Configure(app => new StartUp(
                    app.ApplicationServices.GetRequiredService<IWebHostEnvironment>(),
                    new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build())
                .Configure(app)))
            .Start();
        _client = _host.GetTestClient();
    }

    private async Task<Guid> CreateLab(Guid teacher, string role, object body)
    {
        using var response = await Send(HttpMethod.Post, "/public/api/v1/teacher/laboratories", teacher, role, body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await Json(response)).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> Copy(Guid user, string role, Guid laboratoryId, object body, string? key = null)
        => Send(HttpMethod.Post, $"/public/api/v1/teacher/laboratories/{laboratoryId}/copy", user, role, body, key);

    private Task<HttpResponseMessage> SubmitFlag(Guid student, Guid laboratoryId, string flag)
        => Send(HttpMethod.Post, $"/public/api/v1/laboratories/{laboratoryId}/flag", student, "student", new { Flag = flag });

    private async Task<string> SecretOf(Guid laboratoryId)
    {
        using var response = await Send(HttpMethod.Get, $"/public/api/v1/teacher/laboratories/{laboratoryId}/flag-secret", _author, "teacher");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await Json(response)).GetProperty("secret").GetString()!;
    }

    private async Task<string> OwnFlag(Guid laboratoryId, Guid student)
        => PersonalFlagFormula.ExpectedFlag("CTF{%s}", await SecretOf(laboratoryId), _personalFlags.StandKey(laboratoryId, student));

    private Task<Guid> HintId(Guid laboratoryId, int order)
        => _db.QueryFirstOrDefaultAsync<Guid>(
            "SELECT id FROM laboratory_hints WHERE laboratory_work_id = @Lab AND order_number = @Order",
            new { Lab = laboratoryId, Order = order }, CancellationToken.None);

    private Task<int> CountFor(Guid laboratoryId, string table)
        => _db.QueryFirstOrDefaultAsync<int>(
            $"SELECT COUNT(*)::int FROM {table} WHERE laboratory_work_id = @Lab", new { Lab = laboratoryId }, CancellationToken.None);

    private Task<int> CopiesOf(Guid laboratoryId)
        => _db.QueryFirstOrDefaultAsync<int>(
            "SELECT COUNT(*)::int FROM laboratory_works WHERE source_laboratory_id = @Lab", new { Lab = laboratoryId }, CancellationToken.None);

    private Task<HttpResponseMessage> Send(HttpMethod method, string path, Guid user, string role, object? body = null, string? key = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(user, role));

        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return _client.SendAsync(request);
    }

    private static string Token(Guid user, string role)
    {
        var jwt = new JwtService(Options.Create(JwtSettings), new HttpContextAccessor());

        return jwt.GenerateAccessToken(new TokenUserDataDto(user, "tests", Guid.NewGuid(), [], [role])).AccessToken;
    }

    private static async Task AssertError(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        using (response)
        {
            Assert.Equal(status, response.StatusCode);
            Assert.Equal(code, (await Json(response)).GetProperty("code").GetString());
        }
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
}
