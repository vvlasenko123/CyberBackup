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
using Application.DTO.Laboratories;
using Domain.Calendar;
using Domain.Laboratories.Enums;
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
/// Персональные флаги CB-18 через настоящий HTTP-конвейер, JWT, сервис, стратегию проверки и обработчик ошибок.
/// Репозиторий — состояние в памяти: две работы (персональная и старая общая), два студента, автор и чужой преподаватель
/// </summary>
public sealed class PersonalFlagTests : IDisposable
{
    private const string StaticFlag = "NEO{static}";

    private static readonly Guid StudentA = Guid.NewGuid();
    private static readonly Guid StudentB = Guid.NewGuid();
    private static readonly Guid Author = Guid.NewGuid();
    private static readonly Guid OtherTeacher = Guid.NewGuid();
    private static readonly Guid Admin = Guid.NewGuid();
    private static readonly Guid PersonalLab = Guid.NewGuid();
    private static readonly Guid StaticLab = Guid.NewGuid();
    private static readonly JwtOptions JwtSettings = new()
    {
        Issuer = "personal-flag-tests",
        Audience = "personal-flag-tests",
        SigningKey = "personal-flag-tests-signing-key-at-least-32-bytes"
    };

    private static readonly PersonalFlagOptions Keys = new()
    {
        StandKeySecret = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=",
        SecretEncryptionKey = "ICEiIyQlJicoKSorLC0uLzAxMjM0NTY3ODk6Ozw9Pj8="
    };

    private readonly PersonalFlagService _personalFlags = new(Options.Create(Keys));
    private readonly LaboratoryFlagHashService _hashes = new();
    private readonly object _gate = new();
    private readonly Dictionary<Guid, LabState> _labs = [];
    private readonly List<(Guid Student, Guid Lab, FlagAttemptRecord Attempt, DateTimeOffset At)> _attempts = [];
    private readonly List<NotificationModel> _notifications = [];
    private readonly List<(Guid Id, LaboratoryFlagWrite Flag, string? Hash)> _created = [];
    private readonly Mock<ILaboratoryRepository> _laboratories = new();
    private readonly IHost _host;
    private readonly HttpClient _client;

    public PersonalFlagTests()
    {
        _labs[PersonalLab] = new LabState(LaboratoryFlagMode.Personal, "NEO{%s}",
            _personalFlags.ProtectSecret(PersonalLab, PersonalFlagFormula.NewSecret()), null);
        // Работа, созданная до CB-18: миграция оставила её в общем режиме, шаблона и секрета нет
        _labs[StaticLab] = new LabState(LaboratoryFlagMode.Static, null, null, _hashes.HashFlag(StaticFlag));

        _laboratories.Setup(x => x.GetStudentLaboratoryDetailsAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, Guid lab, CancellationToken _) =>
            {
                lock (_gate)
                {
                    return _labs.TryGetValue(lab, out var state)
                        ? new GetLaboratoryDetailsResponse
                        {
                            Id = lab,
                            HasFlag = true,
                            MaxPoints = 10,
                            FlagMode = state.Mode,
                            FlagTemplate = state.Mode == LaboratoryFlagMode.Personal ? state.Template : null
                        }
                        : null;
                }
            });
        _laboratories.Setup(x => x.GetExpectedFlagHashAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid lab, CancellationToken _) => _labs.TryGetValue(lab, out var state) ? state.Hash : null);
        _laboratories.Setup(x => x.GetFlagSettingsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid lab, CancellationToken _) =>
            {
                lock (_gate)
                {
                    return _labs.TryGetValue(lab, out var state) ? state.Settings() : null;
                }
            });
        _laboratories.Setup(x => x.GetTeacherFlagSettingsAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid lab, Guid teacher, bool includeAll, CancellationToken _) =>
            {
                lock (_gate)
                {
                    return _labs.TryGetValue(lab, out var state) && (includeAll || teacher == Author)
                        ? state.Settings()
                        : null;
                }
            });
        _laboratories.Setup(x => x.ReplaceFlagSecretAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid lab, Guid teacher, bool includeAll, string secret, CancellationToken _) =>
            {
                lock (_gate)
                {
                    if (!_labs.TryGetValue(lab, out var state) || !(includeAll || teacher == Author)
                        || state.Mode != LaboratoryFlagMode.Personal)
                    {
                        return false;
                    }

                    _labs[lab] = state with { Secret = secret };

                    return true;
                }
            });
        _laboratories.Setup(x => x.GetFlagCandidateStudentIdsAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, Guid exclude, CancellationToken _) =>
                new[] { StudentA, StudentB, Guid.NewGuid() }.Where(x => x != exclude).ToList());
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

                    if (!history.IsSolved && history.RecentFailedAttemptsUtc.Count >= window.MaxFailedAttempts)
                    {
                        return new FlagAttemptRecordResult(false, history, 0);
                    }

                    _attempts.Add((student, lab, attempt, window.NowUtc.AddTicks(_attempts.Count)));

                    return new FlagAttemptRecordResult(true, history, 10);
                }
            });
        _laboratories.Setup(x => x.GetForeignFlagNotificationContextAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, Guid student, Guid owner, CancellationToken _) => new ForeignFlagNotificationContext
            {
                TeacherId = Author,
                LaboratoryTitle = "SQL-инъекции",
                StudentFullName = student == StudentA ? "Студент А" : "Студент Б",
                OwnerFullName = owner == StudentA ? "Студент А" : "Студент Б"
            });
        _laboratories.Setup(x => x.GetForeignFlagAttemptsAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<GetForeignFlagAttemptsRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid lab, Guid teacher, bool includeAll, GetForeignFlagAttemptsRequest request,
                CancellationToken _) =>
            {
                lock (_gate)
                {
                    if (!_labs.ContainsKey(lab) || !(includeAll || teacher == Author))
                    {
                        return null;
                    }

                    var items = _attempts
                        .Where(x => x.Lab == lab && x.Attempt.ForeignFlagOwnerId is not null)
                        .Select(x => new ForeignFlagAttemptDto
                        {
                            StudentId = x.Student,
                            OwnerId = x.Attempt.ForeignFlagOwnerId,
                            AttemptedAtUtc = x.At
                        })
                        .ToList();

                    return new PagedResultDto<ForeignFlagAttemptDto>(items, items.Count, request.Page, request.PageSize);
                }
            });
        _laboratories.Setup(x => x.GetTeacherLaboratoryDetailsAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid lab, Guid teacher, bool includeAll, CancellationToken _) =>
            {
                lock (_gate)
                {
                    return _labs.TryGetValue(lab, out var state) && (includeAll || teacher == Author)
                        ? new GetTeacherLaboratoryDetailsResponse
                        {
                            Id = lab,
                            HasFlag = true,
                            FlagMode = state.Mode,
                            FlagTemplate = state.Template,
                            HasFlagSecret = state.Secret is not null,
                            HasExpectedFlag = state.Hash is not null
                        }
                        : null;
                }
            });
        _laboratories.Setup(x => x.CreateLaboratoryAsync(
                It.IsAny<Guid>(), It.IsAny<CreateLaboratoryRequest>(), It.IsAny<string?>(),
                It.IsAny<LaboratoryFlagWrite>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CreateLaboratoryRequest _, string? hash, LaboratoryFlagWrite flag, Guid _,
                CancellationToken _) =>
            {
                lock (_gate)
                {
                    _created.Add((id, flag, hash));
                }

                return id;
            });

        var notifications = new Mock<INotificationRepository>();
        notifications.Setup(x => x.CreateAsync(It.IsAny<NotificationModel>(), It.IsAny<CancellationToken>()))
            .Callback((NotificationModel model, CancellationToken _) =>
            {
                lock (_gate)
                {
                    _notifications.Add(model);
                }
            })
            .Returns(Task.CompletedTask);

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
                services.AddSingleton(notifications.Object);
                services.AddSingleton(Mock.Of<INotificationPushService>());
                services.AddSingleton(Mock.Of<IPostRepository>());
                services.AddSingleton<ILaboratoryFlagHashService>(_hashes);
                services.AddSingleton<IPersonalFlagService>(_personalFlags);
                services.AddScoped<LaboratoryFlagVerifier>();
                services.AddScoped<PersonalLaboratoryFlagVerifier>();
                services.AddScoped<ILaboratoryFlagVerifier, LaboratoryFlagModeVerifier>();
                services.AddSingleton(TimeProvider.System);
                services.AddSingleton<IOptions<FlagAttemptOptions>>(Options.Create(new FlagAttemptOptions()));
                services.AddSingleton<IFlagAttemptLimiter, FlagAttemptLimiter>();
                services.AddScoped<ILaboratoryReportUploadRequestFactory, LaboratoryReportUploadRequestFactory>();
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
    public async Task Each_student_sees_an_own_stand_key_and_never_the_secret()
    {
        using var detailsA = await Send(HttpMethod.Get, $"/public/api/v1/laboratories/{PersonalLab}", StudentA, "student");
        using var detailsB = await Send(HttpMethod.Get, $"/public/api/v1/laboratories/{PersonalLab}", StudentB, "student");
        using var again = await Send(HttpMethod.Get, $"/public/api/v1/laboratories/{PersonalLab}", StudentA, "student");
        var rawA = await detailsA.Content.ReadAsStringAsync();
        var keyA = JsonDocument.Parse(rawA).RootElement.GetProperty("standKey").GetString();
        var bodyB = await Json(detailsB);

        Assert.Equal(HttpStatusCode.OK, detailsA.StatusCode);
        Assert.Equal(_personalFlags.StandKey(PersonalLab, StudentA), keyA);
        Assert.Equal(keyA, (await Json(again)).GetProperty("standKey").GetString());
        Assert.NotEqual(keyA, bodyB.GetProperty("standKey").GetString());
        Assert.Equal(1, bodyB.GetProperty("flagMode").GetInt32());
        Assert.Equal("NEO{%s}", bodyB.GetProperty("flagTemplate").GetString());
        Assert.DoesNotContain(Secret(PersonalLab), rawA);
        Assert.DoesNotContain(_labs[PersonalLab].Secret!, rawA);
        Assert.DoesNotContain("secret", rawA, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Own_personal_flag_is_accepted()
    {
        using var response = await SubmitFlag(StudentA, PersonalLab, $"  {FlagOf(StudentA)} ");
        var body = await Json(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(body.GetProperty("isCorrect").GetBoolean());
        Assert.Equal("Флаг принят", body.GetProperty("message").GetString());
        Assert.Null(Single(StudentA).Attempt.ForeignFlagOwnerId);
        Assert.Empty(_notifications);
    }

    [Fact]
    public async Task Neighbour_flag_is_rejected_marked_and_reported_to_the_author()
    {
        using var response = await SubmitFlag(StudentA, PersonalLab, FlagOf(StudentB));
        var body = await Json(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(body.GetProperty("isCorrect").GetBoolean());
        // Для студента — обычная неверная попытка: ни слова о том, чей это флаг
        Assert.Equal("Флаг неверный", body.GetProperty("message").GetString());
        Assert.Equal(9, body.GetProperty("remainingAttempts").GetInt32());
        Assert.DoesNotContain(StudentB.ToString(), await response.Content.ReadAsStringAsync());

        var attempt = Single(StudentA);
        Assert.False(attempt.Attempt.IsCorrect);
        Assert.Equal(StudentB, attempt.Attempt.ForeignFlagOwnerId);

        var notification = Assert.Single(_notifications);
        Assert.Equal(Author, notification.UserId);
        Assert.Equal("Сдан чужой флаг", notification.Title);
        Assert.Contains("Студент А", notification.Message);
        Assert.Contains("Студент Б", notification.Message);
    }

    [Fact]
    public async Task Random_wrong_flag_is_not_marked_and_does_not_read_the_student_list()
    {
        using var otherShape = await SubmitFlag(StudentA, PersonalLab, "NEO{guess}");
        using var sameShape = await SubmitFlag(StudentA, PersonalLab, "NEO{0000000000000000}");

        Assert.False((await Json(otherShape)).GetProperty("isCorrect").GetBoolean());
        Assert.False((await Json(sameShape)).GetProperty("isCorrect").GetBoolean());
        Assert.All(_attempts, x => Assert.Null(x.Attempt.ForeignFlagOwnerId));
        Assert.Empty(_notifications);
        _laboratories.Verify(x => x.GetFlagCandidateStudentIdsAsync(
            PersonalLab, StudentA, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Static_flag_of_an_old_laboratory_works_as_before()
    {
        using var details = await Send(HttpMethod.Get, $"/public/api/v1/laboratories/{StaticLab}", StudentA, "student");
        var body = await Json(details);
        using var wrong = await SubmitFlag(StudentA, StaticLab, FlagOf(StudentB));
        using var right = await SubmitFlag(StudentB, StaticLab, StaticFlag);
        using var shared = await SubmitFlag(StudentA, StaticLab, StaticFlag);

        Assert.Equal(0, body.GetProperty("flagMode").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("standKey").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("flagTemplate").ValueKind);
        Assert.False((await Json(wrong)).GetProperty("isCorrect").GetBoolean());
        Assert.True((await Json(right)).GetProperty("isCorrect").GetBoolean());
        Assert.True((await Json(shared)).GetProperty("isCorrect").GetBoolean());
        Assert.All(_attempts, x => Assert.Null(x.Attempt.ForeignFlagOwnerId));
        _laboratories.Verify(x => x.GetFlagSettingsAsync(StaticLab, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Attempt_limit_applies_to_personal_flags_including_foreign_ones()
    {
        for (var i = 0; i < 10; i++)
        {
            using var wrong = await SubmitFlag(StudentA, PersonalLab, FlagOf(StudentB));
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        }

        using var own = await SubmitFlag(StudentA, PersonalLab, FlagOf(StudentA));

        Assert.Equal(HttpStatusCode.TooManyRequests, own.StatusCode);
        Assert.Equal("laboratory_flag.attempts_exceeded", (await Json(own)).GetProperty("code").GetString());
        Assert.Equal(10, _notifications.Count);
    }

    [Theory]
    [InlineData("teacher")]
    [InlineData("admin")]
    public async Task Author_and_admin_see_the_secret_without_caching(string role)
    {
        var user = role == "admin" ? Admin : Author;

        using var response = await Send(HttpMethod.Get, $"/public/api/v1/teacher/laboratories/{PersonalLab}/flag-secret", user, role);
        var body = await Json(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Secret(PersonalLab), body.GetProperty("secret").GetString());
        Assert.Equal("NEO{%s}", body.GetProperty("template").GetString());
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Secret_is_hidden_from_students_other_teachers_and_anonymous_users()
    {
        var path = $"/public/api/v1/teacher/laboratories/{PersonalLab}/flag-secret";

        using var student = await Send(HttpMethod.Get, path, StudentA, "student");
        using var otherTeacher = await Send(HttpMethod.Get, path, OtherTeacher, "teacher");
        using var regenerateByOther = await Send(HttpMethod.Post, path + "/regenerate", OtherTeacher, "teacher");
        using var regenerateByStudent = await Send(HttpMethod.Post, path + "/regenerate", StudentA, "student");
        using var anonymous = await _client.GetAsync(path);
        using var teacherDetails = await Send(HttpMethod.Get, $"/public/api/v1/teacher/laboratories/{PersonalLab}", Author, "teacher");
        var details = await teacherDetails.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Forbidden, student.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, otherTeacher.StatusCode);
        Assert.Equal("laboratory.not_found", (await Json(otherTeacher)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NotFound, regenerateByOther.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, regenerateByStudent.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.OK, teacherDetails.StatusCode);
        Assert.True(JsonDocument.Parse(details).RootElement.GetProperty("hasFlagSecret").GetBoolean());
        Assert.DoesNotContain(Secret(PersonalLab), details);
        Assert.DoesNotContain(_labs[PersonalLab].Secret!, details);
    }

    [Fact]
    public async Task Static_laboratory_has_no_secret()
    {
        using var response = await Send(HttpMethod.Get, $"/public/api/v1/teacher/laboratories/{StaticLab}/flag-secret", Author, "teacher");
        using var regenerate = await Send(HttpMethod.Post, $"/public/api/v1/teacher/laboratories/{StaticLab}/flag-secret/regenerate", Author, "teacher");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("laboratory.flag_secret_unavailable", (await Json(response)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Conflict, regenerate.StatusCode);
    }

    [Fact]
    public async Task Regenerating_the_secret_changes_every_student_flag()
    {
        var oldFlagA = FlagOf(StudentA);
        var oldFlagB = FlagOf(StudentB);
        var oldSecret = Secret(PersonalLab);

        using var regenerate = await Send(HttpMethod.Post,
            $"/public/api/v1/teacher/laboratories/{PersonalLab}/flag-secret/regenerate", Author, "teacher");
        var body = await Json(regenerate);

        Assert.Equal(HttpStatusCode.OK, regenerate.StatusCode);
        Assert.Matches("^[0-9a-f]{64}$", body.GetProperty("secret").GetString());
        Assert.NotEqual(oldSecret, body.GetProperty("secret").GetString());
        Assert.Equal(body.GetProperty("secret").GetString(), Secret(PersonalLab));
        Assert.NotEqual(oldFlagA, FlagOf(StudentA));
        Assert.NotEqual(oldFlagB, FlagOf(StudentB));

        using var stale = await SubmitFlag(StudentA, PersonalLab, oldFlagA);
        using var fresh = await SubmitFlag(StudentB, PersonalLab, FlagOf(StudentB));

        Assert.False((await Json(stale)).GetProperty("isCorrect").GetBoolean());
        Assert.Null(Single(StudentA).Attempt.ForeignFlagOwnerId);
        Assert.True((await Json(fresh)).GetProperty("isCorrect").GetBoolean());
    }

    [Fact]
    public async Task Foreign_flag_attempts_are_listed_only_for_the_author()
    {
        (await SubmitFlag(StudentA, PersonalLab, FlagOf(StudentB))).Dispose();
        var path = $"/public/api/v1/teacher/laboratories/{PersonalLab}/foreign-flag-attempts?page=1&pageSize=500";

        using var author = await Send(HttpMethod.Get, path, Author, "teacher");
        using var other = await Send(HttpMethod.Get, path, OtherTeacher, "teacher");
        using var student = await Send(HttpMethod.Get, path, StudentB, "student");
        var page = await Json(author);

        Assert.Equal(HttpStatusCode.OK, author.StatusCode);
        Assert.Equal(1, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(100, page.GetProperty("pageSize").GetInt32());
        var item = page.GetProperty("items")[0];
        Assert.Equal(StudentA, item.GetProperty("studentId").GetGuid());
        Assert.Equal(StudentB, item.GetProperty("ownerId").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, student.StatusCode);
    }

    [Fact]
    public async Task Creating_a_personal_laboratory_stores_an_encrypted_secret_and_the_template()
    {
        using var response = await Send(HttpMethod.Post, "/public/api/v1/teacher/laboratories", Author, "teacher",
            NewLab(flagMode: 1, template: "  CTF[%s]  "));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var created = Assert.Single(_created);
        Assert.Equal(LaboratoryFlagMode.Personal, created.Flag.Mode);
        Assert.Equal("CTF[%s]", created.Flag.Template);
        Assert.StartsWith("v1:", created.Flag.NewSecretProtected);
        Assert.Matches("^[0-9a-f]{64}$", _personalFlags.UnprotectSecret(created.Id, created.Flag.NewSecretProtected!));
        Assert.Null(created.Hash);
    }

    [Fact]
    public async Task Creating_without_a_mode_keeps_the_static_flag()
    {
        using var response = await Send(HttpMethod.Post, "/public/api/v1/teacher/laboratories", Author, "teacher",
            NewLab(flagMode: null, template: null, expectedFlag: StaticFlag));
        using var missingFlag = await Send(HttpMethod.Post, "/public/api/v1/teacher/laboratories", Author, "teacher",
            NewLab(flagMode: 0, template: null));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var created = Assert.Single(_created);
        Assert.Equal(LaboratoryFlagMode.Static, created.Flag.Mode);
        Assert.Null(created.Flag.NewSecretProtected);
        Assert.Equal(_hashes.HashFlag(StaticFlag), created.Hash);
        Assert.Equal(HttpStatusCode.BadRequest, missingFlag.StatusCode);
        Assert.Equal("laboratory.expected_flag_required", (await Json(missingFlag)).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("NEO{}", 1, "laboratory.flag_template_invalid")]
    [InlineData("NEO{%s}{%s}", 1, "laboratory.flag_template_invalid")]
    [InlineData("NEO {%s}", 1, "laboratory.flag_template_invalid")]
    [InlineData("NEO{%s}", 7, "laboratory.flag_mode_invalid")]
    public async Task Invalid_flag_settings_are_rejected(string template, int mode, string code)
    {
        using var response = await Send(HttpMethod.Post, "/public/api/v1/teacher/laboratories", Author, "teacher",
            NewLab(flagMode: mode, template: template));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, (await Json(response)).GetProperty("code").GetString());
        Assert.Empty(_created);
    }

    [Fact]
    public async Task Personal_mode_is_unavailable_without_server_keys()
    {
        var unavailable = new PersonalFlagService(Options.Create(new PersonalFlagOptions()));
        var service = new LaboratoryService(_laboratories.Object, Mock.Of<ILaboratoryReportFileStorage>(), _hashes,
            new FixedUser(Author, Domain.User.Enums.UserRole.Teacher), Mock.Of<INotificationPushService>(),
            Mock.Of<INotificationRepository>(), Mock.Of<IPostRepository>(), Mock.Of<IGroupRepository>(),
            Mock.Of<ILaboratoryFlagVerifier>(),
            new FlagAttemptLimiter(Options.Create(new FlagAttemptOptions()), TimeProvider.System), unavailable);

        var error = await Assert.ThrowsAsync<LaboratoryException>(() => service.CreateLaboratoryAsync(
            new CreateLaboratoryRequest
            {
                Title = "Работа",
                Description = "Описание",
                Block = "Блок",
                Difficulty = LaboratoryDifficulty.Easy,
                MaxPoints = 10,
                HasFlag = true,
                FlagMode = LaboratoryFlagMode.Personal
            },
            CancellationToken.None));

        Assert.Equal("laboratory.personal_flags_unavailable", error.Code);
        Assert.Empty(_created);
    }

    private static object NewLab(int? flagMode, string? template, string? expectedFlag = null)
    {
        var lab = new Dictionary<string, object?>
        {
            ["title"] = "Работа",
            ["description"] = "Описание",
            ["block"] = "Блок",
            ["difficulty"] = 1,
            ["maxPoints"] = 10,
            ["hasFlag"] = true,
            ["expectedFlag"] = expectedFlag,
            ["flagTemplate"] = template
        };

        if (flagMode is not null)
        {
            lab["flagMode"] = flagMode;
        }

        return lab;
    }

    private string Secret(Guid lab) => _personalFlags.UnprotectSecret(lab, _labs[lab].Secret!);

    private string FlagOf(Guid student) => PersonalFlagFormula.ExpectedFlag(
        _labs[PersonalLab].Template!,
        Secret(PersonalLab),
        _personalFlags.StandKey(PersonalLab, student));

    private (Guid Student, Guid Lab, FlagAttemptRecord Attempt, DateTimeOffset At) Single(Guid student)
    {
        lock (_gate)
        {
            return _attempts.Last(x => x.Student == student);
        }
    }

    private Task<HttpResponseMessage> SubmitFlag(Guid student, Guid lab, string flag) =>
        Send(HttpMethod.Post, $"/public/api/v1/laboratories/{lab}/flag", student, "student", new { flag });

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

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    private FlagAttemptHistory History(Guid student, Guid lab, FlagAttemptWindow window)
    {
        var own = _attempts.Where(x => x.Student == student && x.Lab == lab).ToList();
        var failures = own
            .Where(x => !x.Attempt.IsCorrect && x.At > window.SinceUtc)
            .Select(x => x.At)
            .OrderDescending()
            .Take(window.MaxFailedAttempts)
            .ToList();

        return new FlagAttemptHistory(own.Any(x => x.Attempt.IsCorrect), failures);
    }

    public void Dispose()
    {
        _client.Dispose();
        _host.Dispose();
    }

    private sealed record LabState(LaboratoryFlagMode Mode, string? Template, string? Secret, string? Hash)
    {
        public LaboratoryFlagSettings Settings() => new(true, Mode, Template, Secret, Hash is not null);
    }

    private sealed class FixedUser(Guid userId, Domain.User.Enums.UserRole role) : IJwtService
    {
        public GeneratedAccessTokenDto GenerateAccessToken(TokenUserDataDto userData) => throw new NotSupportedException();

        public CurrentTokenUserDto GetCurrentUser() => new(userId, role);
    }
}
