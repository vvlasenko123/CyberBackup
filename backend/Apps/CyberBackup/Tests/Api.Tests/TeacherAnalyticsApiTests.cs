using System.Net;
using Api.Tests.Support;
using Application.Abstractions.Services.Analytics.Contracts;
using Application.DTO.Analytics;
using Moq;
using Xunit;

namespace Api.Tests;

/// <summary>
/// Маршрут аналитики группы через настоящий HTTP-конвейер: роли, владение группой (решает SQL, здесь —
/// ответ репозитория), валидация периода. Числа на PostgreSQL проверяет TeacherAnalyticsPostgresTests.
/// </summary>
public sealed class TeacherAnalyticsApiTests : IDisposable
{
    private static readonly Guid Teacher = Guid.NewGuid();
    private static readonly Guid OwnGroup = Guid.NewGuid();
    private static readonly Guid ForeignGroup = Guid.NewGuid();

    private readonly Mock<IGroupAnalyticsRepository> _repository = new();
    private readonly AnalyticsTestHost _host;

    public TeacherAnalyticsApiTests()
    {
        _repository.Setup(x => x.GetGroupAnalyticsAsync(
                It.IsAny<Guid>(), It.IsAny<AnalyticsPeriod>(), It.IsAny<Guid>(), It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid group, AnalyticsPeriod period, Guid teacher, bool includeAll, CancellationToken _) =>
                group == OwnGroup || includeAll
                    ? new GroupAnalyticsResponse
                    {
                        GroupId = group,
                        GroupName = "БИБ-01",
                        From = period.From,
                        To = period.To,
                        Summary = new GroupAnalyticsSummaryDto { StudentCount = 3, AttendancePercent = null }
                    }
                    : null);
        _host = new AnalyticsTestHost(_repository.Object);
    }

    private static string Url(Guid group, string query = "") => $"/public/api/v1/teacher/analytics/groups/{group}{query}";

    [Fact]
    public async Task Anonymous_gets_401()
    {
        using var response = await _host.Get(Url(OwnGroup), null, null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        VerifyNotQueried();
    }

    [Fact]
    public async Task Student_gets_403()
    {
        using var response = await _host.Get(Url(OwnGroup), Guid.NewGuid(), "student");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        VerifyNotQueried();
    }

    [Fact]
    public async Task Teacher_gets_own_group_for_the_default_twelve_weeks()
    {
        using var response = await _host.Get(Url(OwnGroup), Teacher, "teacher");
        var body = await AnalyticsTestHost.Json(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("БИБ-01", body.GetProperty("groupName").GetString());
        Assert.Equal("2026-09-08", body.GetProperty("from").GetString());
        Assert.Equal("2026-11-30", body.GetProperty("to").GetString());
        Assert.Equal(3, body.GetProperty("summary").GetProperty("studentCount").GetInt32());
        Assert.Equal(System.Text.Json.JsonValueKind.Null,
            body.GetProperty("summary").GetProperty("attendancePercent").ValueKind);
        _repository.Verify(x => x.GetGroupAnalyticsAsync(OwnGroup,
            new AnalyticsPeriod(new DateOnly(2026, 9, 8), new DateOnly(2026, 11, 30)), Teacher, false,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Teacher_gets_404_for_a_group_he_does_not_teach()
    {
        using var response = await _host.Get(Url(ForeignGroup), Teacher, "teacher");
        var body = await AnalyticsTestHost.Json(response);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("group.not_found", body.GetProperty("code").GetString());
        Assert.DoesNotContain("БИБ", body.ToString());
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("superadmin")]
    public async Task Admins_see_any_group(string role)
    {
        var admin = Guid.NewGuid();

        using var response = await _host.Get(Url(ForeignGroup), admin, role);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        _repository.Verify(x => x.GetGroupAnalyticsAsync(ForeignGroup, It.IsAny<AnalyticsPeriod>(), admin, true,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("?from=2026-11-30&to=2026-11-01")]
    [InlineData("?from=2025-11-24&to=2026-11-30")]
    [InlineData("?from=1999-12-31&to=2000-01-31")]
    [InlineData("?from=2026-12-01")]
    public async Task Invalid_period_gets_400_without_a_query(string query)
    {
        using var response = await _host.Get(Url(OwnGroup, query), Teacher, "teacher");
        var body = await AnalyticsTestHost.Json(response);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("analytics.period_invalid", body.GetProperty("code").GetString());
        VerifyNotQueried();
    }

    [Theory]
    [InlineData("?from=30.11.2026")]
    [InlineData("?to=not-a-date")]
    public async Task Malformed_date_gets_400(string query)
    {
        using var response = await _host.Get(Url(OwnGroup, query), Teacher, "teacher");

        // Тело ошибки модели (request.invalid) задаёт StartUp.ConfigureServices, хост теста его не вызывает
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        VerifyNotQueried();
    }

    [Theory]
    [InlineData("?from=2025-11-25&to=2026-11-30", 2025, 11, 25, 2026, 11, 30)]
    [InlineData("?from=2026-11-30&to=2026-11-30", 2026, 11, 30, 2026, 11, 30)]
    [InlineData("?from=2026-10-01", 2026, 10, 1, 2026, 11, 30)]
    [InlineData("?to=2026-06-30", 2026, 4, 8, 2026, 6, 30)]
    public async Task Boundary_periods_are_accepted(string query, int fy, int fm, int fd, int ty, int tm, int td)
    {
        using var response = await _host.Get(Url(OwnGroup, query), Teacher, "teacher");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        _repository.Verify(x => x.GetGroupAnalyticsAsync(OwnGroup,
            new AnalyticsPeriod(new DateOnly(fy, fm, fd), new DateOnly(ty, tm, td)), Teacher, false,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Non_guid_group_gets_404()
    {
        using var response = await _host.Get("/public/api/v1/teacher/analytics/groups/abc", Teacher, "teacher");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        VerifyNotQueried();
    }

    private void VerifyNotQueried() => _repository.Verify(x => x.GetGroupAnalyticsAsync(
        It.IsAny<Guid>(), It.IsAny<AnalyticsPeriod>(), It.IsAny<Guid>(), It.IsAny<bool>(),
        It.IsAny<CancellationToken>()), Times.Never);

    public void Dispose() => _host.Dispose();
}
