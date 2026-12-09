using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Api;
using Api.Controllers;
using Api.Extensions;
using Api.Mappings;
using Api.Tests.Support;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Groups;
using Application.Abstractions.Services.Groups.Contracts;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.Abstractions.UseCases.Calendar;
using Application.Abstractions.UseCases.Calendar.Contracts;
using Application.DTO.Laboratories;
using Domain.User.Enums;
using AutoMapper;
using Domain.Calendar;
using Domain.Repositories;
using Infrastructure.Auth.Options;
using Infrastructure.Auth.Services;
using Infrastructure.Core.Controllers;
using Infrastructure.Exceptions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Moq;
using Security.Host.Cors;
using Security.Host.Cors.Options;
using Xunit;

namespace Api.Tests;

/// <summary>
/// Права ролей на маршрутах, которые меняют оценки, работы, группы, пользователей и календарь (CB-7, ТиППИ: авторизация).
/// Настоящий конвейер <c>StartUp.Configure</c> и JWT. Запрещённая роль получает 403 <c>access.forbidden</c> до контроллера,
/// аноним — 401 <c>auth.required</c>. Разрешённая роль доходит до настоящего сервиса Application: в теле — его код проверки.
/// </summary>
public sealed class RoleAccessMatrixTests : IDisposable
{
    private static readonly JwtOptions JwtSettings = new()
    {
        Issuer = "role-matrix-tests", Audience = "role-matrix-tests", SigningKey = new string('r', 64),
    };

    private static readonly string Id = Guid.NewGuid().ToString();

    private readonly LaboratoryServiceHarness _laboratories = new();
    private readonly Mock<ICalendarEventRepository> _calendar = new();
    private readonly IHost _host;
    private readonly HttpClient _client;

    public RoleAccessMatrixTests()
    {
        _host = new HostBuilder().ConfigureWebHost(web => web.UseTestServer().UseEnvironment("Testing")
            .ConfigureServices(services =>
            {
                services.AddCyberControllers();
                services.AddControllers().AddApplicationPart(typeof(UserController).Assembly);
                services.AddSingleton<IOptions<CyberCorsOptions>>(
                    Options.Create(new CyberCorsOptions { Origins = ["http://localhost"] }));
                services.AddCyberDefaultCors();
                services.AddHealthChecks();
                services.AddSignalR();
                services.AddHttpContextAccessor();
                services.AddSingleton<IOptions<JwtOptions>>(Options.Create(JwtSettings));
                services.AddCyberJwtAuthentication();
                services.AddScoped<IJwtService, JwtService>();
                services.AddSingleton<IMapper>(new MapperConfiguration(c => c.AddProfile<CalendarEventMapper>()).CreateMapper());

                // Настоящие сервисы Application поверх Moq-хранилищ
                services.AddScoped<ILaboratoryService>(sp => _laboratories.Create(sp.GetRequiredService<IJwtService>()));
                services.AddSingleton(Mock.Of<Application.Abstractions.Services.Laboratories.GradebookExport.IGradebookExportService>());
                services.AddSingleton(_laboratories.Storage.Object);
                services.AddScoped<IGroupService>(_ => new GroupService(_laboratories.Groups.Object));
                services.AddSingleton(_calendar.Object);
                services.AddSingleton(Mock.Of<IUserRepository>());
                services.AddSingleton(_laboratories.NotificationStore.Object);
                services.AddSingleton(_laboratories.Push.Object);
                services.AddSingleton<ILogger<CalendarEventService>>(NullLogger<CalendarEventService>.Instance);
                services.AddScoped<ICalendarEventService, CalendarEventService>();
                services.AddScoped<ICreateCalendarEventUseCaseManager, CreateCalendarEventUseCaseManager>();
                services.AddScoped<IGetCalendarEventsUseCaseManager, GetCalendarEventsUseCaseManager>();
            })
            .Configure(app => new StartUp(
                    app.ApplicationServices.GetRequiredService<IWebHostEnvironment>(),
                    new ConfigurationBuilder().Build())
                .Configure(app)))
            .Start();
        _client = _host.GetTestClient();
    }

    public static TheoryData<string, string, string> ForbiddenCalls => new()
    {
        // Проверка отчёта и ведомость — только преподаватель и администраторы
        { "student", "POST", $"/public/api/v1/teacher/reports/{Id}/review" },
        { "student", "GET", $"/public/api/v1/teacher/reports/{Id}" },
        { "student", "PUT", $"/public/api/v1/teacher/gradebook/{Id}" },
        { "student", "GET", "/public/api/v1/teacher/gradebook/export" },
        { "student", "GET", "/public/api/v1/teacher/gradebook/matrix" },
        { "student", "GET", "/public/api/v1/teacher/reports" },
        { "student", "GET", "/public/api/v1/teacher/reports/summary" },
        // Создание и правка работ, секрет персонального флага
        { "student", "POST", "/public/api/v1/teacher/laboratories" },
        { "student", "PUT", $"/public/api/v1/teacher/laboratories/{Id}" },
        { "student", "GET", $"/public/api/v1/teacher/laboratories/{Id}/flag-secret" },
        // Методичку прикладывает и убирает только преподаватель или администратор; студент читает её по своему маршруту
        { "student", "PUT", $"/public/api/v1/teacher/laboratories/{Id}/manual" },
        { "student", "DELETE", $"/public/api/v1/teacher/laboratories/{Id}/manual" },
        { "student", "GET", $"/public/api/v1/teacher/laboratories/{Id}/manual" },
        { "student", "GET", $"/public/api/v1/teacher/analytics/groups/{Id}" },
        // Группы и пользователи — только администраторы
        { "student", "POST", "/public/api/v1/admin/groups" },
        { "teacher", "POST", "/public/api/v1/admin/groups" },
        { "teacher", "POST", $"/public/api/v1/admin/groups/{Id}/students/{Id}" },
        { "teacher", "GET", $"/public/api/v1/admin/groups/{Id}/laboratories" },
        { "student", "GET", $"/public/api/v1/admin/groups/{Id}/laboratories" },
        { "teacher", "POST", "/public/api/v1/user/create" },
        { "teacher", "PUT", $"/public/api/v1/user/update/{Id}" },
        { "teacher", "DELETE", $"/public/api/v1/user/delete/{Id}" },
        { "student", "GET", "/public/api/v1/user/get-all" },
        { "teacher", "POST", "/public/api/v1/user/bulk-import" },
        { "teacher", "POST", "/public/api/v1/user/bulk-import/preview" },
        { "student", "POST", "/public/api/v1/user/bulk-import/preview" },
        { "teacher", "DELETE", $"/public/api/v1/user/{Id}/avatar" },
        // Тестовое письмо — только суперадминистратор
        { "admin", "POST", "/public/api/v1/admin/mail/test" },
        { "teacher", "POST", "/public/api/v1/admin/mail/test" },
        // Вопросы студента задаёт только студент; новости публикует преподаватель или админ
        { "teacher", "GET", "/public/api/v1/questions/my" },
        { "admin", "POST", "/public/api/v1/questions" },
        { "student", "POST", "/public/api/v1/posts" },
        { "student", "DELETE", $"/public/api/v1/posts/{Id}" },
        // Календарь: события создают и удаляют только преподаватель и администраторы (как на экране календаря)
        { "student", "DELETE", $"/public/calendar/event/{Id}" },
        { "student", "POST", "/public/calendar/event" },
    };

    [Theory]
    [MemberData(nameof(ForbiddenCalls))]
    public async Task Role_outside_the_route_policy_is_forbidden(string role, string method, string path)
    {
        using var response = await Send(method, path, role);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(ErrorCodes.AccessForbidden, await Code(response));
        _laboratories.Repository.VerifyNoOtherCalls();
        _laboratories.Groups.VerifyNoOtherCalls();
        _calendar.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("POST", "/public/api/v1/teacher/laboratories")]
    [InlineData("PUT", "/public/api/v1/teacher/gradebook/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/public/api/v1/admin/groups")]
    [InlineData("POST", "/public/calendar/event")]
    [InlineData("GET", "/public/calendar/events")]
    [InlineData("GET", "/public/calendar/deadlines")]
    [InlineData("GET", "/public/api/v1/teacher/reports/summary")]
    [InlineData("GET", "/public/api/v1/teacher/gradebook/matrix")]
    [InlineData("PUT", "/public/api/v1/teacher/laboratories/00000000-0000-0000-0000-000000000001/manual")]
    [InlineData("GET", "/public/api/v1/laboratories/00000000-0000-0000-0000-000000000001/manual")]
    public async Task Anonymous_request_is_rejected_before_any_service(string method, string path)
    {
        using var response = await Send(method, path, role: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(ErrorCodes.AuthRequired, await Code(response));
        _laboratories.Repository.VerifyNoOtherCalls();
        _calendar.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("teacher")]
    [InlineData("admin")]
    [InlineData("superadmin")]
    public async Task Reviewers_reach_the_review_rules(string role)
    {
        using var response = await Send("POST", $"/public/api/v1/teacher/reports/{Id}/review", role, """{"status":4}""");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.LaboratoryReviewPointsRequired, await Code(response));
    }

    [Theory]
    [InlineData("teacher")]
    [InlineData("admin")]
    public async Task Teachers_and_admins_reach_the_gradebook_rules(string role)
    {
        using var response = await Send("PUT", $"/public/api/v1/teacher/gradebook/{Id}", role,
            """{"lessonsAttended":5,"totalLessons":4}""");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.GradebookAttendanceInvalid, await Code(response));
    }

    [Theory]
    [InlineData("teacher")]
    [InlineData("superadmin")]
    public async Task Teachers_and_admins_reach_the_laboratory_rules(string role)
    {
        using var response = await Send("POST", "/public/api/v1/teacher/laboratories", role, """{"title":" "}""");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.LaboratoryTitleRequired, await Code(response));
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("superadmin")]
    public async Task Administrators_reach_the_group_rules(string role)
    {
        using var response = await Send("POST", "/public/api/v1/admin/groups", role, """{"name":"   "}""");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.GroupNameRequired, await Code(response));
        _laboratories.Groups.Verify(x => x.CreateGroupAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("teacher")]
    [InlineData("admin")]
    public async Task Teachers_and_admins_reach_the_calendar_rules(string role)
    {
        using var response = await Send("POST", "/public/calendar/event", role,
            """{"title":"Защита","eventType":0,"startsAtUtc":"2026-12-10T10:00:00Z","endsAtUtc":"2026-12-10T09:00:00Z"}""");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.CalendarInvalidDates, await Code(response));
        _calendar.Verify(x => x.CreateAsync(It.IsAny<CalendarEventModel>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Works_of_a_missing_group_are_404_and_of_an_existing_group_are_listed()
    {
        var known = Guid.NewGuid();
        _laboratories.Groups.Setup(x => x.GetGroupLaboratoriesAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid group, int _, CancellationToken _) => group == known
                ? [new Application.DTO.Groups.GroupLaboratoryDto { Title = "SQL Workshop", Students = 25, Submitted = 23 }]
                : null);

        using var missing = await Send("GET", $"/public/api/v1/admin/groups/{Guid.NewGuid()}/laboratories", "admin");
        using var found = await Send("GET", $"/public/api/v1/admin/groups/{known}/laboratories", "superadmin");

        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(ErrorCodes.GroupNotFound, await Code(missing));
        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        using var json = JsonDocument.Parse(await found.Content.ReadAsStringAsync());
        Assert.Equal(23, json.RootElement[0].GetProperty("submitted").GetInt32());
        _laboratories.Groups.Verify(x => x.GetGroupLaboratoriesAsync(known, 200, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("student", UserRole.Student)]
    [InlineData("teacher", UserRole.Teacher)]
    [InlineData("admin", UserRole.Admin)]
    public async Task Every_role_reads_its_own_deadlines_in_a_bounded_window(string role, UserRole expected)
    {
        _laboratories.Repository
            .Setup(x => x.GetDeadlinesAsync(It.IsAny<Guid>(), It.IsAny<UserRole>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new LaboratoryDeadlineDto { LaboratoryId = Guid.Empty, Title = "XSS Workshop", Block = "Веб", DeadlineAtUtc = new DateTimeOffset(2026, 12, 2, 18, 59, 0, TimeSpan.Zero) }]);

        using var response = await Send("GET", "/public/calendar/deadlines?from=2026-12-01T00:00:00Z&to=2027-01-01T00:00:00Z", role);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using (var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()))
        {
            Assert.Equal("XSS Workshop", json.RootElement[0].GetProperty("title").GetString());
        }
        // Роль и пользователь — из токена, окно и предел строк — от сервера
        _laboratories.Repository.Verify(x => x.GetDeadlinesAsync(It.IsAny<Guid>(), expected,
            new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero),
            500, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("?from=2027-01-01T00:00:00Z&to=2026-12-01T00:00:00Z")]
    [InlineData("?from=2026-01-01T00:00:00Z&to=2027-06-01T00:00:00Z")]
    public async Task Deadline_window_must_be_ordered_and_short(string query)
    {
        using var response = await Send("GET", "/public/calendar/deadlines" + query, "student");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.CalendarRangeInvalid, await Code(response));
        _laboratories.Repository.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("teacher", false)]
    [InlineData("admin", true)]
    [InlineData("superadmin", true)]
    public async Task Review_queue_passes_the_filters_and_ownership_to_the_repository(string role, bool includeAll)
    {
        _laboratories.Repository
            .Setup(x => x.GetTeacherReportSummaryAsync(It.IsAny<GetTeacherReportSummaryRequest>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TeacherReportSummaryDto { Pending = 6, PendingLong = 2, LongWaitDays = 5 });
        _laboratories.Repository
            .Setup(x => x.GetTeacherReportsAsync(It.IsAny<GetTeacherReportListRequest>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResultDto<TeacherReportListItemDto>([], 0, 1, 100));

        using var summary = await Send("GET", "/public/api/v1/teacher/reports/summary?groupName=%D0%A0%D0%98-101", role);
        using var list = await Send("GET", "/public/api/v1/teacher/reports?pending=true&sort=oldest&pageSize=500&search=SQL", role);

        Assert.Equal(HttpStatusCode.OK, summary.StatusCode);
        using (var json = JsonDocument.Parse(await summary.Content.ReadAsStringAsync()))
        {
            Assert.Equal(6, json.RootElement.GetProperty("pending").GetInt32());
            Assert.Equal(2, json.RootElement.GetProperty("pendingLong").GetInt32());
        }
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        _laboratories.Repository.Verify(x => x.GetTeacherReportSummaryAsync(
            It.Is<GetTeacherReportSummaryRequest>(r => r.GroupName == "РИ-101"), It.IsAny<Guid>(), includeAll, It.IsAny<CancellationToken>()), Times.Once);
        // Размер страницы ограничен сервером, порядок и фильтр очереди доходят до SQL
        _laboratories.Repository.Verify(x => x.GetTeacherReportsAsync(
            It.Is<GetTeacherReportListRequest>(r => r.Pending && r.Sort == TeacherReportSort.Oldest && r.PageSize == 100 && r.Search == "SQL"),
            It.IsAny<Guid>(), includeAll, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("teacher", false)]
    [InlineData("admin", true)]
    public async Task Gradebook_matrix_is_paged_and_scoped_by_role(string role, bool includeAll)
    {
        _laboratories.Repository
            .Setup(x => x.GetTeacherGradebookMatrixAsync(It.IsAny<GetTeacherGradebookMatrixRequest>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TeacherGradebookMatrixResponse { Page = 1, PageSize = 100, MaxColumns = 60 });

        using var response = await Send("GET", "/public/api/v1/teacher/gradebook/matrix?groupName=G&page=0&pageSize=1000", role);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        _laboratories.Repository.Verify(x => x.GetTeacherGradebookMatrixAsync(
            It.Is<GetTeacherGradebookMatrixRequest>(r => r.GroupName == "G" && r.Page == 1 && r.PageSize == 100),
            It.IsAny<Guid>(), includeAll, It.IsAny<CancellationToken>()), Times.Once);
    }

    public void Dispose()
    {
        _client.Dispose();
        _host.Dispose();
    }

    private async Task<HttpResponseMessage> Send(string method, string path, string? role, string body = "{}")
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (path.Contains("/bulk-import", StringComparison.Ordinal))
        {
            // Маршрут принимает только multipart: без него ответ был бы 415 до проверки прав
            request.Content = new MultipartFormDataContent { { new ByteArrayContent([1]), "file", "students.rtf" } };
        }
        else if (method is "POST" or "PUT")
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        if (role is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(role));
        }

        return await _client.SendAsync(request);
    }

    private static async Task<string?> Code(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        return json.RootElement.GetProperty("code").GetString();
    }

    private static string Token(string role)
    {
        var now = DateTime.UtcNow;

        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: JwtSettings.Issuer,
            audience: JwtSettings.Audience,
            claims: [new Claim("sub", Guid.NewGuid().ToString()), new Claim("role", role)],
            notBefore: now.AddMinutes(-1),
            expires: now.AddMinutes(10),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtSettings.SigningKey)), SecurityAlgorithms.HmacSha256)));
    }
}
