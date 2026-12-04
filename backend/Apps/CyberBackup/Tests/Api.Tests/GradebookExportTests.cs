using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Api;
using Api.Controllers;
using Api.Extensions;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Groups.Contracts;
using Application.Abstractions.Services.Laboratories;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.Abstractions.Services.Laboratories.GradebookExport;
using Application.Abstractions.Services.Posts.Contracts;
using Application.Abstractions.Services.Questions.Contracts;
using Application.DTO.Auth;
using Application.DTO.Laboratories;
using ClosedXML.Excel;
using Domain.Repositories;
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
/// Выгрузка ведомости в xlsx (EXTRA-PERF): потоковая запись, лимит строк, не больше N одновременных выгрузок (429),
/// роли и область данных преподавателя
/// </summary>
public sealed class GradebookExportTests : IDisposable
{
    private static readonly Guid TeacherId = Guid.NewGuid();
    private static readonly JwtOptions JwtSettings = new()
    {
        Issuer = "gradebook-export-tests",
        Audience = "gradebook-export-tests",
        SigningKey = "gradebook-export-tests-signing-key-32-bytes"
    };

    private readonly Mock<ILaboratoryRepository> _laboratories = new();
    private readonly GradebookExportOptions _options = new() { MaxConcurrentExports = 1, MaxRows = 3, RetryAfterSeconds = 7 };
    private readonly IHost _host;
    private readonly HttpClient _client;
    private TaskCompletionSource? _hold;
    private List<GradebookExportRowDto> _rows =
    [
        new() { FullName = "Иванов Иван", GroupName = "КБ-1", TotalPoints = 42 },
        new() { FullName = "=HYPERLINK(\"http://evil\")", GroupName = "КБ-1", TotalPoints = 0 },
        new() { FullName = "Пётр\u0001 Петров", GroupName = "", TotalPoints = 7 }
    ];

    public GradebookExportTests()
    {
        _laboratories.Setup(x => x.GetTeacherGradebookForExportAsync(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .Returns(async (Guid _, bool _, int limit, CancellationToken _) =>
            {
                if (_hold is not null) await _hold.Task;
                return (IReadOnlyCollection<GradebookExportRowDto>)_rows.Take(limit).ToList();
            });

        _host = new HostBuilder().ConfigureWebHost(web => web
            .UseTestServer()
            .UseEnvironment("Testing")
            .ConfigureServices(services =>
            {
                services.AddCyberControllers();
                services.AddControllers().AddApplicationPart(typeof(TeacherGradebookController).Assembly);
                services.AddCyberDefaultCors();
                services.AddSingleton<IOptions<CyberCorsOptions>>(
                    Options.Create(new CyberCorsOptions { Origins = ["http://localhost"] }));
                services.AddHealthChecks();
                services.AddSignalR();
                services.AddHttpContextAccessor();
                services.AddSingleton<IOptions<JwtOptions>>(Options.Create(JwtSettings));
                services.AddCyberJwtAuthentication();
                services.AddScoped<IJwtService, JwtService>();
                services.AddSingleton(_laboratories.Object);
                services.AddSingleton(Mock.Of<ILaboratoryService>());
                services.AddSingleton(Options.Create(_options));
                services.AddSingleton<GradebookExportGate>();
                services.AddScoped<IGradebookExportService, GradebookExportService>();
                services.AddSingleton(Mock.Of<IQuestionRepository>());
                services.AddSingleton(Mock.Of<IGroupRepository>());
                services.AddSingleton(Mock.Of<INotificationRepository>());
                services.AddSingleton(Mock.Of<INotificationPushService>());
                services.AddSingleton(Mock.Of<IPostRepository>());
            })
            .Configure(app => new StartUp(
                    app.ApplicationServices.GetRequiredService<IWebHostEnvironment>(),
                    new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build())
                .Configure(app)))
            .Start();
        _client = _host.GetTestClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _host.Dispose();
    }

    [Theory]
    [InlineData("teacher", false)]
    [InlineData("admin", true)]
    [InlineData("superadmin", true)]
    public async Task Export_returns_a_readable_workbook_with_text_cells(string role, bool includeAll)
    {
        using var response = await _client.SendAsync(Request(role));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            response.Content.Headers.ContentType?.MediaType);
        using var workbook = new XLWorkbook(await response.Content.ReadAsStreamAsync());
        var sheet = workbook.Worksheet("Ведомость");
        Assert.Equal(["ФИО", "Группа", "Баллы"], Enumerable.Range(1, 3).Select(x => sheet.Cell(1, x).GetString()));
        Assert.True(sheet.Cell(1, 1).Style.Font.Bold);
        Assert.Equal("Иванов Иван", sheet.Cell(2, 1).GetString());
        Assert.Equal(42, sheet.Cell(2, 3).GetValue<int>());
        Assert.False(sheet.Cell(3, 1).HasFormula);
        Assert.Equal("=HYPERLINK(\"http://evil\")", sheet.Cell(3, 1).GetString());
        Assert.Equal("Пётр Петров", sheet.Cell(4, 1).GetString());
        Assert.True(sheet.Cell(5, 1).IsEmpty());
        _laboratories.Verify(x => x.GetTeacherGradebookForExportAsync(TeacherId, includeAll, _options.MaxRows + 1,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Export_above_the_row_limit_is_refused_without_a_file()
    {
        _rows = Enumerable.Range(0, 10).Select(x => new GradebookExportRowDto { FullName = $"Студент {x}" }).ToList();

        using var response = await _client.SendAsync(Request("teacher"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("gradebook.export_too_large", body.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Export_while_all_slots_are_busy_gets_429_and_the_slot_is_released()
    {
        _hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = _client.SendAsync(Request("teacher"));
        await WaitUntil(() => _laboratories.Invocations.Count == 1);

        using (var busy = await _client.SendAsync(Request("teacher")))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, busy.StatusCode);
            Assert.Equal(TimeSpan.FromSeconds(7), busy.Headers.RetryAfter?.Delta);
        }

        _hold.SetResult();
        using (var done = await first)
        {
            Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        }

        _hold = null;
        using var again = await _client.SendAsync(Request("teacher"));
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
    }

    [Theory]
    [InlineData("student", HttpStatusCode.Forbidden)]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    public async Task Only_teachers_and_admins_can_export(string? role, HttpStatusCode expected)
    {
        using var response = await _client.SendAsync(Request(role));

        Assert.Equal(expected, response.StatusCode);
        _laboratories.VerifyNoOtherCalls();
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }

    private static HttpRequestMessage Request(string? role)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/public/api/v1/teacher/gradebook/export");
        if (role is not null)
        {
            var jwt = new JwtService(Options.Create(JwtSettings), new HttpContextAccessor());
            var token = jwt.GenerateAccessToken(new TokenUserDataDto(TeacherId, "tests", Guid.NewGuid(), [], [role]));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        }

        return request;
    }
}
