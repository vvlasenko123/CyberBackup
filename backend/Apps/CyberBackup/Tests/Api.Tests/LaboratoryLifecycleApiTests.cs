using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Api;
using Api.Controllers;
using Api.Errors;
using Api.Extensions;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Groups.Contracts;
using Application.Abstractions.Services.Laboratories;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.DTO.Auth;
using Application.DTO.Groups;
using Application.DTO.Laboratories;
using Infrastructure.Auth.Options;
using Infrastructure.Auth.Services;
using Infrastructure.Core.Controllers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moq;
using Security.Host.Cors;
using Security.Host.Cors.Options;
using Xunit;

namespace Api.Tests;

/// <summary>
/// Маршруты переноса и архива (CB-21) без БД: роли, владение (автор — своё, администратор — всё), валидация
/// и заголовок Idempotency-Key. SQL проверяется в <see cref="LaboratoryCopyArchivePostgresTests"/>
/// </summary>
public sealed class LaboratoryLifecycleApiTests : IDisposable
{
    private static readonly Guid Author = Guid.NewGuid();
    private static readonly Guid OtherTeacher = Guid.NewGuid();
    private static readonly Guid Admin = Guid.NewGuid();
    private static readonly Guid Student = Guid.NewGuid();
    private static readonly Guid Lab = Guid.NewGuid();
    private static readonly Guid OwnGroup = Guid.NewGuid();
    private static readonly JwtOptions JwtSettings = new()
    {
        Issuer = "lifecycle-tests",
        Audience = "lifecycle-tests",
        SigningKey = "laboratory-lifecycle-tests-signing-key-32-bytes"
    };

    private readonly Mock<ILaboratoryLifecycleRepository> _repository = new();
    private readonly IHost _host;
    private readonly HttpClient _client;

    public LaboratoryLifecycleApiTests()
    {
        // Работа принадлежит автору; администратору доступна любая
        _repository.Setup(x => x.GetCopySourcesAsync(
                It.IsAny<IReadOnlyCollection<Guid>?>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<Guid>(),
                It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid>? _, string? _, int _, Guid teacher, bool includeAll, CancellationToken _) =>
                includeAll || teacher == Author
                    ? [new LaboratoryCopySource { Id = Lab, Title = "Работа" }]
                    : []);
        _repository.Setup(x => x.CommitCopyAsync(It.IsAny<LaboratoryCopyPlan>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LaboratoryCopyCommitResult());
        _repository.Setup(x => x.ArchiveAsync(Lab, It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, Guid teacher, bool includeAll, DateTimeOffset now, CancellationToken _) =>
                includeAll || teacher == Author ? now : null);
        _repository.Setup(x => x.DeleteOrArchiveAsync(Lab, It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, Guid teacher, bool includeAll, DateTimeOffset now, CancellationToken _) =>
                includeAll || teacher == Author
                    ? new LaboratoryRemoveResult(LaboratoryRemoveOutcome.Archived, now)
                    : new LaboratoryRemoveResult(LaboratoryRemoveOutcome.NotFound, null));
        var groups = new Mock<IGroupRepository>();
        groups.Setup(x => x.GetTeacherGroupsAsync(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new GetGroupListItemDto { Id = OwnGroup, Name = "РИ-1" }]);

        _host = new HostBuilder().ConfigureWebHost(web => web
            .UseTestServer()
            .UseEnvironment("Testing")
            .ConfigureServices(services =>
            {
                services.AddCyberControllers();
                services.AddControllers().AddApplicationPart(typeof(TeacherLaboratoryLifecycleController).Assembly);
                services.AddCyberApiErrors();
                services.AddCyberDefaultCors();
                services.AddSingleton<IOptions<CyberCorsOptions>>(
                    Options.Create(new CyberCorsOptions { Origins = ["http://localhost"] }));
                services.AddHealthChecks();
                services.AddSignalR();
                services.AddHttpContextAccessor();
                services.AddSingleton<IOptions<JwtOptions>>(Options.Create(JwtSettings));
                services.AddCyberJwtAuthentication();
                services.AddScoped<IJwtService, JwtService>();
                services.AddSingleton(_repository.Object);
                services.AddSingleton(groups.Object);
                services.AddSingleton(Mock.Of<INotificationPushService>());
                services.AddSingleton<IPersonalFlagService>(new PersonalFlagService(Options.Create(new PersonalFlagOptions())));
                services.AddSingleton(TimeProvider.System);
                services.AddScoped<ILaboratoryLifecycleService, LaboratoryLifecycleService>();
            })
            .Configure(app => new StartUp(
                    app.ApplicationServices.GetRequiredService<IWebHostEnvironment>(),
                    new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build())
                .Configure(app)))
            .Start();
        _client = _host.GetTestClient();
    }

    [Theory]
    [InlineData("copy")]
    [InlineData("archive")]
    [InlineData("unarchive")]
    public async Task Anonymous_gets_401_and_student_gets_403(string action)
    {
        using var anonymous = await _client.PostAsJsonAsync($"/public/api/v1/teacher/laboratories/{Lab}/{action}", new { });
        using var student = await Send(HttpMethod.Post, $"/public/api/v1/teacher/laboratories/{Lab}/{action}", Student, "student", new { });

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, student.StatusCode);
        Assert.Equal("access.forbidden", (await Json(student)).GetProperty("code").GetString());
        _repository.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Foreign_teacher_gets_404_for_copy_archive_and_delete()
    {
        using var copy = await Send(HttpMethod.Post, $"/public/api/v1/teacher/laboratories/{Lab}/copy", OtherTeacher, "teacher", new { });
        using var archive = await Send(HttpMethod.Post, $"/public/api/v1/teacher/laboratories/{Lab}/archive", OtherTeacher, "teacher");
        using var delete = await Send(HttpMethod.Delete, $"/public/api/v1/teacher/laboratories/{Lab}", OtherTeacher, "teacher");

        foreach (var response in new[] { copy, archive, delete })
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("laboratory.not_found", (await Json(response)).GetProperty("code").GetString());
        }

        _repository.Verify(x => x.CommitCopyAsync(It.IsAny<LaboratoryCopyPlan>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("teacher")]
    [InlineData("admin")]
    [InlineData("superadmin")]
    public async Task Author_and_admins_copy_with_the_idempotency_key(string role)
    {
        var user = role == "teacher" ? Author : Admin;

        using var response = await Send(HttpMethod.Post, $"/public/api/v1/teacher/laboratories/{Lab}/copy", user, role,
            new { GroupIds = new[] { OwnGroup }, PeriodLabel = "2027" }, "copy_key-1");
        var body = await Json(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Работа (2027)", body.GetProperty("title").GetString());
        _repository.Verify(x => x.GetCopySourcesAsync(
            It.IsAny<IReadOnlyCollection<Guid>?>(), null, 1, user, role != "teacher", It.IsAny<CancellationToken>()), Times.Once);
        _repository.Verify(x => x.CommitCopyAsync(
            It.Is<LaboratoryCopyPlan>(p => p.IdempotencyKey == "copy_key-1" && p.GroupIds.Single() == OwnGroup && p.RequestHash.Length == 64),
            It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Delete_answers_archived_when_the_repository_keeps_student_data()
    {
        using var response = await Send(HttpMethod.Delete, $"/public/api/v1/teacher/laboratories/{Lab}", Author, "teacher");
        var body = await Json(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("archived", body.GetProperty("result").GetString());
    }

    [Theory]
    [InlineData("{\"groupIds\":[\"11111111-1111-1111-1111-111111111111\"]}", 403, "laboratory.groups_forbidden")]
    [InlineData("{\"shiftDays\":0}", 400, "laboratory_copy.shift_invalid")]
    [InlineData("{\"flagSecret\":3}", 400, "laboratory_copy.flag_secret_invalid")]
    [InlineData("{\"deadlineAtUtc\":\"2030-01-01T00:00:00Z\",\"shiftDays\":5}", 400, "laboratory_copy.deadline_conflict")]
    [InlineData("{\"shiftDays\":\"много\"}", 400, "request.invalid")]
    public async Task Invalid_copy_settings_are_rejected_before_writing(string json, int status, string code)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/public/api/v1/teacher/laboratories/{Lab}/copy")
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(Author, "teacher"));

        using var response = await _client.SendAsync(request);

        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(code, (await Json(response)).GetProperty("code").GetString());
        _repository.Verify(x => x.CommitCopyAsync(It.IsAny<LaboratoryCopyPlan>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Malformed_idempotency_key_is_rejected()
    {
        using var response = await Send(HttpMethod.Post, "/public/api/v1/teacher/laboratories/copy", Author, "teacher",
            new { LaboratoryIds = new[] { Lab } }, new string('k', 65));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("request.idempotency_key_invalid", (await Json(response)).GetProperty("code").GetString());
    }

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

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    public void Dispose()
    {
        _client.Dispose();
        _host.Dispose();
    }
}
