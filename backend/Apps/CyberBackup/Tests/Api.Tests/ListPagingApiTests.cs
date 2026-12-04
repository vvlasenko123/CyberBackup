using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Api;
using Api.Controllers;
using Api.Extensions;
using Api.Mappings;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Groups.Contracts;
using Application.Abstractions.Services.Questions.Contracts;
using Application.Abstractions.UseCases.Calendar.Contracts;
using Application.Abstractions.UseCases.User.Contracts;
using Application.DTO;
using Application.DTO.Auth;
using Application.DTO.Groups;
using Application.DTO.Laboratories;
using Application.DTO.Questions;
using AutoMapper;
using Domain.Calendar;
using Domain.User;
using Domain.User.Enums;
using Domain.User.ValueObjects;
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
/// Обратно совместимая пагинация (EXTRA-PERF): без параметров — прежний массив, с ними — страница
/// { items, totalCount, page, pageSize } с серверным пределом 100; календарь — окно from/to не длиннее 400 дней
/// </summary>
public sealed class ListPagingApiTests : IDisposable
{
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly JwtOptions JwtSettings = new()
    {
        Issuer = "paging-tests", Audience = "paging-tests", SigningKey = "paging-tests-signing-key-at-least-32-bytes"
    };

    private readonly Mock<IGetUserUseCaseManager> _users = new();
    private readonly Mock<IGroupService> _groups = new();
    private readonly Mock<IQuestionService> _questions = new();
    private readonly Mock<IGetCalendarEventsUseCaseManager> _calendar = new();
    private readonly IHost _host;
    private readonly HttpClient _client;

    public ListPagingApiTests()
    {
        var user = new UserModel(UserId, new Email("a@urfu.ru"), new FullName("Иванов Иван"), new PasswordHash("x"),
            UserRole.Student, true, false, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, null, null, null, null);
        _users.Setup(x => x.Execute(It.IsAny<CancellationToken>())).ReturnsAsync([user]);
        _users.Setup(x => x.Execute(It.IsAny<PageQuery>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PageQuery page, string? _, CancellationToken _) =>
                new PagedResultDto<UserModel>([user], 250, page.Page, page.PageSize));
        _users.Setup(x => x.Execute(It.IsAny<PageQuery>(), It.IsAny<string?>(), It.IsAny<IReadOnlyCollection<UserRole>?>(),
                It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserListPage([user], 250,
                new Dictionary<Guid, IReadOnlyList<string>> { [UserId] = ["РИ-101", "РИ-102"] },
                new Dictionary<UserRole, int> { [UserRole.Student] = 240, [UserRole.Teacher] = 7, [UserRole.Admin] = 2, [UserRole.SuperAdmin] = 1 }));
        _groups.Setup(x => x.GetGroupsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([new GetGroupListItemDto { Name = "КБ-1" }]);
        _groups.Setup(x => x.GetGroupsPageAsync(It.IsAny<PageQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PageQuery page, CancellationToken _) =>
                new PagedResultDto<GetGroupListItemDto>([new GetGroupListItemDto { Name = "КБ-1" }], 41, page.Page, page.PageSize));
        _groups.Setup(x => x.GetUngroupedStudentsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _groups.Setup(x => x.GetUngroupedStudentsPageAsync(It.IsAny<PageQuery>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PageQuery page, string? _, CancellationToken _) =>
                new PagedResultDto<GroupMemberDto>([], 0, page.Page, page.PageSize));
        _questions.Setup(x => x.GetMyQuestionsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _questions.Setup(x => x.GetMyQuestionsPageAsync(It.IsAny<PageQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PageQuery page, CancellationToken _) =>
                new PagedResultDto<QuestionListItemDto>([], 3, page.Page, page.PageSize));
        _calendar.Setup(x => x.Execute(It.IsAny<CalendarEventRange?>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);

        _host = new HostBuilder().ConfigureWebHost(web => web
            .UseTestServer()
            .UseEnvironment("Testing")
            .ConfigureServices(services =>
            {
                services.AddCyberControllers();
                services.AddControllers().AddApplicationPart(typeof(UserController).Assembly);
                services.AddCyberDefaultCors();
                services.AddSingleton<IOptions<CyberCorsOptions>>(
                    Options.Create(new CyberCorsOptions { Origins = ["http://localhost"] }));
                services.AddHealthChecks();
                services.AddSignalR();
                services.AddHttpContextAccessor();
                services.AddSingleton<IOptions<JwtOptions>>(Options.Create(JwtSettings));
                services.AddCyberJwtAuthentication();
                services.AddScoped<IJwtService, JwtService>();
                services.AddSingleton<IMapper>(new MapperConfiguration(c =>
                {
                    c.AddProfile<UserMapper>();
                    c.AddProfile<CalendarEventMapper>();
                }).CreateMapper());
                services.AddSingleton(_users.Object);
                services.AddSingleton(Mock.Of<ICreateUserUseCaseManager>());
                services.AddSingleton(Mock.Of<IUpdateUserUseCaseManager>());
                services.AddSingleton(Mock.Of<IDeleteUserUseCaseManager>());
                services.AddSingleton(_groups.Object);
                services.AddSingleton(_questions.Object);
                services.AddSingleton(Mock.Of<IQuestionAttachmentStorage>());
                services.AddSingleton(_calendar.Object);
                services.AddSingleton(Mock.Of<ICreateCalendarEventUseCaseManager>());
                services.AddSingleton(Mock.Of<ICalendarEventService>());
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
    [InlineData("/public/api/v1/user/get-all", "admin")]
    [InlineData("/public/api/v1/admin/groups", "superadmin")]
    [InlineData("/public/api/v1/admin/groups/ungrouped-students", "admin")]
    [InlineData("/public/api/v1/questions/my", "student")]
    [InlineData("/public/calendar/events", "teacher")]
    public async Task Without_paging_parameters_the_old_array_is_returned(string path, string role)
    {
        using var response = await Get(path, role);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonValueKind.Array, (await Json(response)).ValueKind);
    }

    [Theory]
    [InlineData("/public/api/v1/user/get-all?page=3&pageSize=20&search=%25ив", "admin", 250, 3, 20)]
    [InlineData("/public/api/v1/user/get-all?page=1&pageSize=1000", "admin", 250, 1, 100)]
    [InlineData("/public/api/v1/user/get-all?pageSize=0", "superadmin", 250, 1, 1)]
    [InlineData("/public/api/v1/admin/groups?page=2", "admin", 41, 2, 20)]
    [InlineData("/public/api/v1/admin/groups/ungrouped-students?page=0&pageSize=50&search=x", "admin", 0, 1, 50)]
    [InlineData("/public/api/v1/questions/my?page=1&pageSize=10", "student", 3, 1, 10)]
    public async Task With_paging_parameters_a_bounded_page_with_total_is_returned(string path, string role,
        int total, int page, int pageSize)
    {
        using var response = await Get(path, role);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await Json(response);
        Assert.Equal(total, body.GetProperty("totalCount").GetInt32());
        Assert.Equal(page, body.GetProperty("page").GetInt32());
        Assert.Equal(pageSize, body.GetProperty("pageSize").GetInt32());
        Assert.Equal(JsonValueKind.Array, body.GetProperty("items").ValueKind);
    }

    [Fact]
    public async Task User_search_is_passed_to_the_service_unchanged()
    {
        using var response = await Get("/public/api/v1/user/get-all?page=1&search=%25_", "admin");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        _users.Verify(x => x.Execute(new PageQuery(1, PageQuery.DefaultPageSize), "%_", null, null, It.IsAny<CancellationToken>()));
    }

    [Theory]
    [InlineData("student", new[] { UserRole.Student })]
    [InlineData("teacher", new[] { UserRole.Teacher })]
    [InlineData("admin", new[] { UserRole.Admin, UserRole.SuperAdmin })]
    public async Task User_list_filters_by_role_and_group_and_returns_groups_and_tab_counts(string role, UserRole[] expected)
    {
        var group = Guid.NewGuid();
        using var response = await Get($"/public/api/v1/user/get-all?page=1&pageSize=15&role={role}&groupId={group}", "admin");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await Json(response);
        Assert.Equal(["РИ-101", "РИ-102"], body.GetProperty("items")[0].GetProperty("groupNames").EnumerateArray().Select(x => x.GetString()));
        var counts = body.GetProperty("roleCounts");
        Assert.Equal(240, counts.GetProperty("student").GetInt32());
        Assert.Equal(7, counts.GetProperty("teacher").GetInt32());
        Assert.Equal(3, counts.GetProperty("admin").GetInt32());
        _users.Verify(x => x.Execute(new PageQuery(1, 15), null,
            It.Is<IReadOnlyCollection<UserRole>?>(r => r != null && r.SequenceEqual(expected)), group, It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task Unknown_role_filter_is_400_before_the_service()
    {
        using var response = await Get("/public/api/v1/user/get-all?page=1&role=root", "admin");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        _users.Verify(x => x.Execute(It.IsAny<PageQuery>(), It.IsAny<string?>(), It.IsAny<IReadOnlyCollection<UserRole>?>(),
            It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("/public/api/v1/user/get-all?page=1", "teacher", HttpStatusCode.Forbidden)]
    [InlineData("/public/api/v1/admin/groups?page=1", "student", HttpStatusCode.Forbidden)]
    [InlineData("/public/api/v1/questions/my?page=1", "teacher", HttpStatusCode.Forbidden)]
    [InlineData("/public/api/v1/user/get-all?page=1", null, HttpStatusCode.Unauthorized)]
    public async Task Paging_keeps_role_checks(string path, string? role, HttpStatusCode expected)
    {
        using var response = await Get(path, role);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Calendar_window_is_passed_in_utc()
    {
        using var response = await Get("/public/calendar/events?from=2026-12-01T00:00:00%2B05:00&to=2027-01-01T00:00:00Z",
            "student");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        _calendar.Verify(x => x.Execute(new CalendarEventRange(new DateTimeOffset(2026, 11, 30, 19, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero)), It.IsAny<CancellationToken>()));
    }

    [Theory]
    [InlineData("from=2026-12-01T00:00:00Z")]
    [InlineData("to=2026-12-01T00:00:00Z")]
    [InlineData("from=2026-12-02T00:00:00Z&to=2026-12-01T00:00:00Z")]
    [InlineData("from=2025-01-01T00:00:00Z&to=2026-12-01T00:00:00Z")]
    public async Task Invalid_calendar_window_is_400(string query)
    {
        using var response = await Get("/public/calendar/events?" + query, "teacher");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("calendar.range_invalid", (await Json(response)).GetProperty("code").GetString());
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    private Task<HttpResponseMessage> Get(string path, string? role)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (role is not null)
        {
            var jwt = new JwtService(Options.Create(JwtSettings), new HttpContextAccessor());
            var token = jwt.GenerateAccessToken(new TokenUserDataDto(UserId, "tests", Guid.NewGuid(), [], [role]));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        }

        return _client.SendAsync(request);
    }
}
