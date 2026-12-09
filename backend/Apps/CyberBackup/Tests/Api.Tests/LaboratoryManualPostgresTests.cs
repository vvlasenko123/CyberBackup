using Api.Tests.Support;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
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
/// Методичка к лабораторной (встреча 04.12.2026) через настоящий HTTP-конвейер, JWT, сервисы и SQL на PostgreSQL;
/// хранилище — в памяти. Автор ведёт группу студента, у второго преподавателя своя группа и свой студент
/// </summary>
public sealed class LaboratoryManualPostgresTests : IAsyncLifetime
{
    private static readonly JwtOptions JwtSettings = new()
    {
        Issuer = "manual-tests",
        Audience = "manual-tests",
        SigningKey = "laboratory-manual-tests-signing-key-at-least-32-bytes"
    };

    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n% методичка со скриншотами\n%%EOF");
    private static readonly byte[] SecondPdf = Encoding.ASCII.GetBytes("%PDF-1.4\n% вторая редакция\n%%EOF");

    private readonly Guid _author = Guid.NewGuid();
    private readonly Guid _otherTeacher = Guid.NewGuid();
    private readonly Guid _student = Guid.NewGuid();
    private readonly Guid _foreignStudent = Guid.NewGuid();
    private readonly Guid _group = Guid.NewGuid();
    private readonly Guid _foreignGroup = Guid.NewGuid();
    private readonly string _schema = "lab_manual_" + Guid.NewGuid().ToString("N");
    private readonly InMemoryManualStorage _storage = new();
    private string _adminConnection = string.Empty;
    private IAsyncDbConnection _db = null!;
    private IHost? _host;
    private HttpClient _client = null!;
    private Guid _lab;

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
                   (@Student, 'student@example.com', 'x', 'Студент', 0, true, false, now(), now()),
                   (@ForeignStudent, 'foreign@example.com', 'x', 'Студент другой группы', 0, true, false, now(), now());
            INSERT INTO groups (id, name, created_at) VALUES (@Group, 'РИ-2026', now()), (@ForeignGroup, 'ФИ-1', now());
            INSERT INTO teacher_groups (teacher_id, group_id, added_at_utc)
            VALUES (@Author, @Group, now()), (@Other, @ForeignGroup, now());
            INSERT INTO user_groups (user_id, group_id) VALUES (@Student, @Group), (@ForeignStudent, @ForeignGroup);
            """,
            new
            {
                Author = _author, Other = _otherTeacher, Student = _student, ForeignStudent = _foreignStudent,
                Group = _group, ForeignGroup = _foreignGroup
            },
            CancellationToken.None);

        StartHost();
        _lab = await CreateLab("Большая лабораторная");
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
    public async Task Teacher_attaches_a_pdf_and_the_assigned_student_opens_it_from_the_card()
    {
        using (var upload = await Upload(_lab, _author, Pdf, "Методичка ЛР-5.pdf"))
        {
            Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
            var body = await Json(upload);
            Assert.Equal("Методичка ЛР-5.pdf", body.GetProperty("fileName").GetString());
            Assert.Equal("application/pdf", body.GetProperty("contentType").GetString());
            Assert.Equal(Pdf.Length, body.GetProperty("sizeBytes").GetInt64());
        }

        // Преподаватель переоткрывает работу и видит сохранённый файл
        var teacherManual = (await Json(await Send(HttpMethod.Get, $"/public/api/v1/teacher/laboratories/{_lab}", _author, "teacher")))
            .GetProperty("manual");
        Assert.Equal("Методичка ЛР-5.pdf", teacherManual.GetProperty("fileName").GetString());

        // Студент назначенной группы видит методичку в карточке и скачивает её
        var studentCard = await Json(await Send(HttpMethod.Get, $"/public/api/v1/laboratories/{_lab}", _student, "student"));
        Assert.Equal(teacherManual.GetProperty("id").GetGuid(), studentCard.GetProperty("manual").GetProperty("id").GetGuid());

        using var download = await Send(HttpMethod.Get, $"/public/api/v1/laboratories/{_lab}/manual", _student, "student");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(Pdf, await download.Content.ReadAsByteArrayAsync());
        Assert.Equal("application/pdf", download.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType);

        using var inline = await Send(HttpMethod.Get, $"/public/api/v1/laboratories/{_lab}/manual?inline=true", _student, "student");
        Assert.Equal("inline", inline.Content.Headers.ContentDisposition?.DispositionType);

        using var teacherDownload = await Send(HttpMethod.Get, $"/public/api/v1/teacher/laboratories/{_lab}/manual", _author, "teacher");
        Assert.Equal(Pdf, await teacherDownload.Content.ReadAsByteArrayAsync());
    }

    [PostgresFact]
    public async Task Reading_the_manual_needs_the_same_rights_as_reading_the_work()
    {
        (await Upload(_lab, _author, Pdf, "m.pdf")).Dispose();

        // Студент чужой группы не видит ни работу, ни методичку; чужой преподаватель — тоже
        await AssertError(await Send(HttpMethod.Get, $"/public/api/v1/laboratories/{_lab}/manual", _foreignStudent, "student"),
            HttpStatusCode.NotFound, "laboratory_manual.not_found");
        await AssertError(await Send(HttpMethod.Get, $"/public/api/v1/teacher/laboratories/{_lab}/manual", _otherTeacher, "teacher"),
            HttpStatusCode.NotFound, "laboratory_manual.not_found");
        using (var anonymous = await _client.GetAsync($"/public/api/v1/laboratories/{_lab}/manual"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }

        // Студент не меняет методичку
        using (var studentUpload = await Upload(_lab, _student, Pdf, "m.pdf", "student"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, studentUpload.StatusCode);
        }

        // Черновик и архив скрывают методичку вместе с работой
        await _db.ExecuteAsync("UPDATE laboratory_works SET is_published = false WHERE id = @Id", new { Id = _lab }, CancellationToken.None);
        await AssertError(await Send(HttpMethod.Get, $"/public/api/v1/laboratories/{_lab}/manual", _student, "student"),
            HttpStatusCode.NotFound, "laboratory_manual.not_found");
        await _db.ExecuteAsync("UPDATE laboratory_works SET is_published = true, archived_at_utc = now() WHERE id = @Id", new { Id = _lab },
            CancellationToken.None);
        await AssertError(await Send(HttpMethod.Get, $"/public/api/v1/laboratories/{_lab}/manual", _student, "student"),
            HttpStatusCode.NotFound, "laboratory_manual.not_found");
    }

    [PostgresFact]
    public async Task Editing_the_work_keeps_the_manual_and_replace_or_remove_are_explicit()
    {
        (await Upload(_lab, _author, Pdf, "first.pdf")).Dispose();
        var firstObject = Assert.Single(_storage.Objects.Keys);

        // Правка текста работы (как мастер: PUT без файла) методичку не трогает
        using (var update = await Send(HttpMethod.Put, $"/public/api/v1/teacher/laboratories/{_lab}", _author, "teacher", LabBody("Новое название")))
        {
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        }

        Assert.Equal("first.pdf", await ManualName(_lab));

        // Замена: новый файл, прежний объект удалён — на него больше никто не ссылается
        (await Upload(_lab, _author, SecondPdf, "second.pdf")).Dispose();
        Assert.Equal("second.pdf", await ManualName(_lab));
        Assert.DoesNotContain(firstObject, _storage.Objects.Keys);
        Assert.Equal(SecondPdf, await (await Send(HttpMethod.Get, $"/public/api/v1/laboratories/{_lab}/manual", _student, "student"))
            .Content.ReadAsByteArrayAsync());

        // Удаление явное и повторяемое
        using (var remove = await Send(HttpMethod.Delete, $"/public/api/v1/teacher/laboratories/{_lab}/manual", _author, "teacher"))
        {
            Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);
        }

        using (var again = await Send(HttpMethod.Delete, $"/public/api/v1/teacher/laboratories/{_lab}/manual", _author, "teacher"))
        {
            Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        }

        Assert.Empty(_storage.Objects);
        var card = await Json(await Send(HttpMethod.Get, $"/public/api/v1/laboratories/{_lab}", _student, "student"));
        Assert.Equal(JsonValueKind.Null, card.GetProperty("manual").ValueKind);
    }

    [PostgresFact]
    public async Task Old_work_without_a_manual_opens_as_before()
    {
        var card = await Json(await Send(HttpMethod.Get, $"/public/api/v1/laboratories/{_lab}", _student, "student"));
        Assert.Equal(JsonValueKind.Null, card.GetProperty("manual").ValueKind);
        Assert.Equal("Большая лабораторная", card.GetProperty("title").GetString());

        await AssertError(await Send(HttpMethod.Get, $"/public/api/v1/laboratories/{_lab}/manual", _student, "student"),
            HttpStatusCode.NotFound, "laboratory_manual.not_found");
    }

    [PostgresFact]
    public async Task Copy_to_a_new_period_shares_the_file_until_one_of_them_replaces_it()
    {
        (await Upload(_lab, _author, Pdf, "2025.pdf")).Dispose();
        using var copied = await Send(HttpMethod.Post, $"/public/api/v1/teacher/laboratories/{_lab}/copy", _author, "teacher",
            new { GroupIds = new[] { _group }, Publish = true });
        Assert.Equal(HttpStatusCode.OK, copied.StatusCode);
        var copy = (await Json(copied)).GetProperty("id").GetGuid();
        Assert.Equal("2025.pdf", await ManualName(copy));
        var shared = Assert.Single(_storage.Objects.Keys);

        // Замена в копии не трогает оригинал: общий объект остаётся
        (await Upload(copy, _author, SecondPdf, "2026.pdf")).Dispose();
        Assert.Equal("2025.pdf", await ManualName(_lab));
        Assert.Equal("2026.pdf", await ManualName(copy));
        Assert.Contains(shared, _storage.Objects.Keys);
        Assert.Equal(Pdf, await Download(_lab));
        Assert.Equal(SecondPdf, await Download(copy));

        // Теперь старый объект нужен только оригиналу: удаление в оригинале убирает и объект
        (await Send(HttpMethod.Delete, $"/public/api/v1/teacher/laboratories/{_lab}/manual", _author, "teacher")).Dispose();
        Assert.DoesNotContain(shared, _storage.Objects.Keys);
        Assert.Equal(SecondPdf, await Download(copy));
    }

    [PostgresFact]
    public async Task Invalid_files_foreign_and_archived_works_leave_no_objects()
    {
        await AssertError(await Upload(_lab, _author, Encoding.UTF8.GetBytes("не pdf"), "fake.pdf"),
            HttpStatusCode.BadRequest, "laboratory_manual.invalid_file_type");
        await AssertError(await Upload(_lab, _author, Encoding.UTF8.GetBytes("текст"), "notes.txt"),
            HttpStatusCode.BadRequest, "laboratory_manual.invalid_file_type");
        await AssertError(await Upload(_lab, _author, null, null), HttpStatusCode.BadRequest, "laboratory_manual.file_required");
        await AssertError(await Upload(_lab, _otherTeacher, Pdf, "m.pdf"), HttpStatusCode.NotFound, "laboratory.not_found");
        await AssertError(await Upload(Guid.NewGuid(), _author, Pdf, "m.pdf"), HttpStatusCode.NotFound, "laboratory.not_found");

        await _db.ExecuteAsync("UPDATE laboratory_works SET archived_at_utc = now() WHERE id = @Id", new { Id = _lab }, CancellationToken.None);
        await AssertError(await Upload(_lab, _author, Pdf, "m.pdf"), HttpStatusCode.Conflict, "laboratory.archived");
        await AssertError(await Send(HttpMethod.Delete, $"/public/api/v1/teacher/laboratories/{_lab}/manual", _author, "teacher"),
            HttpStatusCode.Conflict, "laboratory.archived");

        Assert.Empty(_storage.Objects);
        Assert.Equal(0, await _db.QueryFirstOrDefaultAsync<int>("SELECT COUNT(*)::int FROM laboratory_manuals", null, CancellationToken.None));
    }

    [PostgresFact]
    public async Task Migration_down_and_up_are_rerunnable()
    {
        var services = new ServiceCollection();
        services.AddInfrastructure();
        services.AddSingleton(_db);
        using var provider = services.BuildServiceProvider();
        var migration = provider.GetServices<IDatabaseMigration>().Single(x => x.Id == "AddLaboratoryManuals_202612090001");

        await migration.MigrateDown(CancellationToken.None);
        Assert.Equal(0, await _db.QueryFirstOrDefaultAsync<int>(
            "SELECT COUNT(*)::int FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = 'laboratory_manuals'",
            null, CancellationToken.None));
        await migration.MigrateUp(CancellationToken.None);
        await migration.MigrateUp(CancellationToken.None);

        (await Upload(_lab, _author, Pdf, "m.pdf")).Dispose();
        Assert.Equal("m.pdf", await ManualName(_lab));
    }

    private void StartHost()
    {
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
                services.AddScoped<ILaboratoryManualRepository, LaboratoryManualRepository>();
                services.AddSingleton<ILaboratoryManualStorage>(_storage);
                services.AddScoped<ILaboratoryManualService, LaboratoryManualService>();
                services.AddScoped<IGroupRepository, GroupRepository>();
                services.AddScoped<INotificationRepository, NotificationRepository>();
                services.AddSingleton(Mock.Of<ILaboratoryReportFileStorage>());
                services.AddSingleton(Mock.Of<INotificationPushService>());
                services.AddSingleton(Mock.Of<IPostRepository>());
                services.AddSingleton<ILaboratoryFlagHashService, LaboratoryFlagHashService>();
                services.AddSingleton(Mock.Of<IPersonalFlagService>());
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

    private object LabBody(string title) => new
    {
        Title = title,
        Description = "Короткое условие: подробности в методичке",
        Difficulty = 2,
        Block = "Веб",
        MaxPoints = 20,
        IsPublished = true,
        GroupIds = new[] { _group }
    };

    private async Task<Guid> CreateLab(string title)
    {
        using var response = await Send(HttpMethod.Post, "/public/api/v1/teacher/laboratories", _author, "teacher", LabBody(title));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await Json(response)).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> Upload(Guid laboratoryId, Guid user, byte[]? content, string? fileName, string role = "teacher")
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"/public/api/v1/teacher/laboratories/{laboratoryId}/manual");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(user, role));
        var form = new MultipartFormDataContent();
        if (content is not null)
        {
            form.Add(new ByteArrayContent(content), "file", fileName!);
        }
        else
        {
            form.Add(new StringContent(string.Empty), "comment");
        }

        request.Content = form;

        return _client.SendAsync(request);
    }

    private async Task<byte[]> Download(Guid laboratoryId)
    {
        using var response = await Send(HttpMethod.Get, $"/public/api/v1/teacher/laboratories/{laboratoryId}/manual", _author, "teacher");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return await response.Content.ReadAsByteArrayAsync();
    }

    private async Task<string?> ManualName(Guid laboratoryId)
    {
        using var response = await Send(HttpMethod.Get, $"/public/api/v1/teacher/laboratories/{laboratoryId}", _author, "teacher");
        var manual = (await Json(response)).GetProperty("manual");

        return manual.ValueKind == JsonValueKind.Null ? null : manual.GetProperty("fileName").GetString();
    }

    private Task<HttpResponseMessage> Send(HttpMethod method, string path, Guid user, string role, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(user, role));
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

    /// <summary>
    /// Хранилище методичек в памяти: видно, какие объекты записаны и какие удалены
    /// </summary>
    private sealed class InMemoryManualStorage : ILaboratoryManualStorage
    {
        public ConcurrentDictionary<string, byte[]> Objects { get; } = new();

        public async Task<string> SaveAsync(Stream content, long length, string extension, string contentType, CancellationToken cancellationToken)
        {
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            var path = $"laboratory-manuals/{Guid.NewGuid():N}{extension}";
            Objects[path] = buffer.ToArray();

            return path;
        }

        public async Task CopyToAsync(string storagePath, Stream destination, long offset, long length, CancellationToken cancellationToken)
            => await destination.WriteAsync(Objects[storagePath].AsMemory((int)offset, (int)length), cancellationToken);

        public Task DeleteAsync(string storagePath, CancellationToken cancellationToken)
        {
            Objects.TryRemove(storagePath, out _);

            return Task.CompletedTask;
        }
    }
}
