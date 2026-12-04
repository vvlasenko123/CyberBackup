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
using Application.DTO.Laboratories;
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
/// Лимит попыток сдачи флага через настоящий HTTP-конвейер, JWT, сервис и обработчик ошибок.
/// Репозиторий — журнал попыток в памяти: блокировка пары «студент — работа» моделируется lock-ом,
/// атомарность на настоящем PostgreSQL проверяет backend/Tests/Laboratory.Flag.Checks
/// </summary>
// CB-11: в коллекции metrics (без параллельного запуска), чтобы точно считать замеры общего Meter
[Collection(global::Tests.Support.MetricsCollection.Name)]
public sealed class FlagAttemptLimitTests : IDisposable
{
    private const string RightFlag = "NEO{right}";

    private static readonly Guid StudentA = Guid.NewGuid();
    private static readonly Guid StudentB = Guid.NewGuid();
    private static readonly Guid Lab1 = Guid.NewGuid();
    private static readonly Guid Lab2 = Guid.NewGuid();
    private static readonly Guid ForeignLab = Guid.NewGuid();
    private static readonly JwtOptions JwtSettings = new()
    {
        Issuer = "flag-limit-tests",
        Audience = "flag-limit-tests",
        SigningKey = "flag-limit-tests-signing-key-at-least-32-bytes"
    };

    private readonly TestTime _time = new();
    private readonly object _gate = new();
    private readonly List<(Guid Student, Guid Lab, bool IsCorrect, DateTimeOffset At)> _attempts = [];
    private readonly Mock<ILaboratoryRepository> _laboratories = new();
    private readonly IHost _host;
    private readonly HttpClient _client;

    public FlagAttemptLimitTests()
    {
        var hashes = new LaboratoryFlagHashService();

        _laboratories.Setup(x => x.GetStudentLaboratoryDetailsAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid student, Guid lab, CancellationToken _) =>
                lab == ForeignLab ? null : new GetLaboratoryDetailsResponse { Id = lab, HasFlag = true, MaxPoints = 10 });
        _laboratories.Setup(x => x.GetExpectedFlagHashAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(hashes.HashFlag(RightFlag));
        _laboratories.Setup(x => x.GetFlagAttemptHistoryAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<FlagAttemptWindow>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid student, Guid lab, FlagAttemptWindow window, CancellationToken _) =>
            {
                lock (_gate)
                {
                    return History(student, lab, window);
                }
            });
        _laboratories.Setup(x => x.SubmitFlagAttemptAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<FlagAttemptRecord>(), It.IsAny<FlagAttemptWindow>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid student, Guid lab, FlagAttemptRecord attempt, FlagAttemptWindow window,
                CancellationToken _) =>
            {
                lock (_gate)
                {
                    var history = History(student, lab, window);

                    // То же правило, что в SQL: пишем, если флаг сдан или неверных в окне меньше лимита
                    if (!history.IsSolved && history.RecentFailedAttemptsUtc.Count >= window.MaxFailedAttempts)
                    {
                        return new FlagAttemptRecordResult(false, history, 0);
                    }

                    _attempts.Add((student, lab, attempt.IsCorrect, window.NowUtc));

                    return new FlagAttemptRecordResult(true, history, 8);
                }
            });

        _host = new HostBuilder().ConfigureWebHost(web => web
            .UseTestServer()
            .UseEnvironment("Testing")
            .ConfigureServices(services =>
            {
                services.AddCyberControllers();
                services.AddControllers().AddApplicationPart(typeof(LaboratoriesController).Assembly);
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
                services.AddSingleton(Mock.Of<ILaboratoryReportFileStorage>());
                services.AddSingleton(Mock.Of<IGroupRepository>());
                services.AddSingleton(Mock.Of<INotificationRepository>());
                services.AddSingleton(Mock.Of<INotificationPushService>());
                services.AddSingleton(Mock.Of<IPostRepository>());
                services.AddSingleton<ILaboratoryFlagHashService>(hashes);
                services.AddScoped<ILaboratoryFlagVerifier, LaboratoryFlagVerifier>();
                services.AddSingleton<TimeProvider>(_time);
                services.AddSingleton<IOptions<FlagAttemptOptions>>(Options.Create(new FlagAttemptOptions()));
                services.AddSingleton<IFlagAttemptLimiter, FlagAttemptLimiter>();
                services.AddScoped<ILaboratoryReportUploadRequestFactory, LaboratoryReportUploadRequestFactory>();
                // CB-18: сервису нужны ключи персональных флагов; здесь они не настроены — только общий флаг
                services.AddSingleton<IPersonalFlagService>(
                    new PersonalFlagService(Options.Create(new PersonalFlagOptions())));
                services.AddScoped<ILaboratoryService, LaboratoryService>();
            })
            .Configure(app => new StartUp(
                    app.ApplicationServices.GetRequiredService<IWebHostEnvironment>(),
                    new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build())
                .Configure(app)))
            .Start();
        _client = _host.GetTestClient();
    }

    [Fact]
    public async Task Ten_wrong_flags_count_down_and_the_eleventh_gets_429()
    {
        for (var expected = 9; expected >= 1; expected--)
        {
            using var wrong = await Submit(StudentA, Lab1, "NEO{wrong}");
            var body = await Json(wrong);

            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
            Assert.False(body.GetProperty("isCorrect").GetBoolean());
            Assert.Equal(expected, body.GetProperty("remainingAttempts").GetInt32());
            Assert.Equal(JsonValueKind.Null, body.GetProperty("retryAfterSeconds").ValueKind);
            _time.Advance(TimeSpan.FromSeconds(10));
        }

        using var tenth = await Submit(StudentA, Lab1, "NEO{wrong}");
        var tenthBody = await Json(tenth);

        Assert.Equal(HttpStatusCode.OK, tenth.StatusCode);
        Assert.Equal(0, tenthBody.GetProperty("remainingAttempts").GetInt32());
        Assert.Equal(900 - 90, tenthBody.GetProperty("retryAfterSeconds").GetInt32());

        using var eleventh = await Submit(StudentA, Lab1, "NEO{wrong}");
        var limited = await Json(eleventh);

        Assert.Equal(HttpStatusCode.TooManyRequests, eleventh.StatusCode);
        Assert.Equal("laboratory_flag.attempts_exceeded", limited.GetProperty("code").GetString());
        Assert.Equal(0, limited.GetProperty("remainingAttempts").GetInt32());
        Assert.Equal(810, limited.GetProperty("retryAfterSeconds").GetInt32());
        Assert.Equal(_time.Start + TimeSpan.FromMinutes(15),
            limited.GetProperty("unlockAtUtc").GetDateTimeOffset());
        Assert.Equal("810", eleventh.Headers.RetryAfter?.ToString());
        Assert.Contains("14 мин", limited.GetProperty("message").GetString());
        Assert.Equal(10, Count(StudentA, Lab1));
    }

    [Fact]
    public async Task Locked_student_gets_429_even_for_the_right_flag_and_it_is_not_recorded()
    {
        await Exhaust(StudentA, Lab1);

        using var right = await Submit(StudentA, Lab1, RightFlag);

        Assert.Equal(HttpStatusCode.TooManyRequests, right.StatusCode);
        Assert.Equal(10, Count(StudentA, Lab1));
        Assert.DoesNotContain(_attempts, x => x.IsCorrect);
    }

    [Fact]
    public async Task Window_slides_and_attempts_come_back_after_fifteen_minutes()
    {
        await Exhaust(StudentA, Lab1);

        _time.Advance(TimeSpan.FromMinutes(15) - TimeSpan.FromSeconds(1));
        using var stillLocked = await Submit(StudentA, Lab1, "NEO{wrong}");
        Assert.Equal(HttpStatusCode.TooManyRequests, stillLocked.StatusCode);
        Assert.Equal(1, (await Json(stillLocked)).GetProperty("retryAfterSeconds").GetInt32());

        _time.Advance(TimeSpan.FromSeconds(1));
        using var unlocked = await Submit(StudentA, Lab1, RightFlag);
        var body = await Json(unlocked);

        Assert.Equal(HttpStatusCode.OK, unlocked.StatusCode);
        Assert.True(body.GetProperty("isCorrect").GetBoolean());
        Assert.Equal(8, body.GetProperty("earnedPoints").GetInt32());
    }

    [Fact]
    public async Task Counters_are_independent_for_students_and_laboratories()
    {
        await Exhaust(StudentA, Lab1);

        using var otherLab = await Submit(StudentA, Lab2, "NEO{wrong}");
        using var otherStudent = await Submit(StudentB, Lab1, "NEO{wrong}");

        Assert.Equal(HttpStatusCode.OK, otherLab.StatusCode);
        Assert.Equal(9, (await Json(otherLab)).GetProperty("remainingAttempts").GetInt32());
        Assert.Equal(HttpStatusCode.OK, otherStudent.StatusCode);
        Assert.Equal(9, (await Json(otherStudent)).GetProperty("remainingAttempts").GetInt32());
    }

    [Fact]
    public async Task Right_flag_after_nine_wrong_is_accepted_and_later_attempts_are_not_limited()
    {
        for (var i = 0; i < 9; i++)
        {
            (await Submit(StudentA, Lab1, "NEO{wrong}")).Dispose();
        }

        using var right = await Submit(StudentA, Lab1, $"  {RightFlag}  ");
        var accepted = await Json(right);

        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
        Assert.True(accepted.GetProperty("isCorrect").GetBoolean());
        Assert.Equal("Флаг принят", accepted.GetProperty("message").GetString());
        Assert.Equal(JsonValueKind.Null, accepted.GetProperty("remainingAttempts").ValueKind);

        for (var i = 0; i < 3; i++)
        {
            using var after = await Submit(StudentA, Lab1, "NEO{wrong}");
            Assert.Equal(HttpStatusCode.OK, after.StatusCode);
            Assert.Equal(JsonValueKind.Null, (await Json(after)).GetProperty("remainingAttempts").ValueKind);
        }
    }

    [Fact]
    public async Task Parallel_wrong_flags_never_exceed_the_limit()
    {
        var responses = await Task.WhenAll(Enumerable.Range(0, 25)
            .Select(_ => Submit(StudentA, Lab1, "NEO{wrong}")));

        Assert.Equal(10, responses.Count(x => x.StatusCode == HttpStatusCode.OK));
        Assert.Equal(15, responses.Count(x => x.StatusCode == HttpStatusCode.TooManyRequests));
        Assert.Equal(10, Count(StudentA, Lab1));

        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    [Fact]
    public async Task Rejected_requests_do_not_spend_attempts()
    {
        using var anonymous = await _client.PostAsJsonAsync($"/public/api/v1/laboratories/{Lab1}/flag", new { flag = "x" });
        using var foreign = await Submit(StudentA, ForeignLab, "NEO{wrong}");
        using var empty = await Submit(StudentA, Lab1, "   ");
        using var tooLong = await Submit(StudentA, Lab1, new string('a', 501));

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal("laboratory.not_found", (await Json(foreign)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Empty(_attempts);
    }

    [Fact]
    public async Task Laboratory_details_restore_counter_and_lock_after_reload()
    {
        using var fresh = await Details(StudentA, Lab1);
        var initial = (await Json(fresh)).GetProperty("flagAttempts");

        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
        Assert.Equal(10, initial.GetProperty("maxAttempts").GetInt32());
        Assert.Equal(10, initial.GetProperty("remainingAttempts").GetInt32());
        Assert.False(initial.GetProperty("isLocked").GetBoolean());

        (await Submit(StudentA, Lab1, "NEO{wrong}")).Dispose();
        using var afterOne = await Details(StudentA, Lab1);
        Assert.Equal(9, (await Json(afterOne)).GetProperty("flagAttempts").GetProperty("remainingAttempts").GetInt32());

        await Exhaust(StudentA, Lab2);
        _time.Advance(TimeSpan.FromMinutes(5));
        using var locked = await Details(StudentA, Lab2);
        var state = (await Json(locked)).GetProperty("flagAttempts");

        Assert.True(state.GetProperty("isLocked").GetBoolean());
        Assert.Equal(0, state.GetProperty("remainingAttempts").GetInt32());
        Assert.Equal(600, state.GetProperty("retryAfterSeconds").GetInt32());
        Assert.Equal(_time.Start + TimeSpan.FromMinutes(15), state.GetProperty("unlockAtUtc").GetDateTimeOffset());

        using var otherStudent = await Details(StudentB, Lab2);
        Assert.False((await Json(otherStudent)).GetProperty("flagAttempts").GetProperty("isLocked").GetBoolean());
    }

    [Fact]
    public async Task Laboratory_details_of_a_foreign_laboratory_are_not_found()
    {
        using var foreign = await Details(StudentA, ForeignLab);

        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        _laboratories.Verify(x => x.GetFlagAttemptHistoryAsync(
            It.IsAny<Guid>(), ForeignLab, It.IsAny<FlagAttemptWindow>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Flag_submissions_are_counted_by_result_without_identifiers()
    {
        using var metrics = new global::Tests.Support.MetricCapture();

        await Exhaust(StudentA, Lab1);
        (await Submit(StudentA, Lab1, "NEO{wrong}")).Dispose();
        (await Submit(StudentB, Lab1, RightFlag)).Dispose();

        Assert.Equal(10, metrics.Sum("cyber.flag.submissions", "result", "incorrect"));
        Assert.Equal(1, metrics.Sum("cyber.flag.submissions", "result", "rate_limited"));
        Assert.Equal(1, metrics.Sum("cyber.flag.submissions", "result", "correct"));
        Assert.All(metrics.Of("cyber.flag.submissions"), x => Assert.Equal(["result"], x.Tags.Keys));
    }

    private Task<HttpResponseMessage> Details(Guid student, Guid lab)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"/public/api/v1/laboratories/{lab}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(student));

        return _client.SendAsync(request);
    }

    private static string Token(Guid student)
    {
        var jwt = new JwtService(Options.Create(JwtSettings), new HttpContextAccessor());

        return jwt.GenerateAccessToken(new TokenUserDataDto(student, "tests", Guid.NewGuid(), [], ["student"])).AccessToken;
    }

    private async Task Exhaust(Guid student, Guid lab)
    {
        for (var i = 0; i < 10; i++)
        {
            using var response = await Submit(student, lab, "NEO{wrong}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    private Task<HttpResponseMessage> Submit(Guid student, Guid lab, string flag)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/public/api/v1/laboratories/{lab}/flag")
        {
            Content = JsonContent.Create(new { flag })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(student));

        return _client.SendAsync(request);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
    }

    private int Count(Guid student, Guid lab)
    {
        lock (_gate)
        {
            return _attempts.Count(x => x.Student == student && x.Lab == lab);
        }
    }

    private FlagAttemptHistory History(Guid student, Guid lab, FlagAttemptWindow window)
    {
        var own = _attempts.Where(x => x.Student == student && x.Lab == lab).ToList();
        var failures = own
            .Where(x => !x.IsCorrect && x.At > window.SinceUtc)
            .Select(x => x.At)
            .OrderDescending()
            .Take(window.MaxFailedAttempts)
            .ToList();

        return new FlagAttemptHistory(own.Any(x => x.IsCorrect), failures);
    }

    public void Dispose()
    {
        _client.Dispose();
        _host.Dispose();
    }

    private sealed class TestTime : TimeProvider
    {
        private DateTimeOffset _now;

        public TestTime()
        {
            _now = Start;
        }

        public DateTimeOffset Start { get; } = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
