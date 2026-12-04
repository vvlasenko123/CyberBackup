using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Api.Services.Laboratories;
using Api.Tests.Support;
using Application.Abstractions.Services.Groups.Contracts;
using Application.Abstractions.Services.Laboratories;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.Abstractions.Services.Posts.Contracts;
using Application.DTO.Laboratories;
using Domain.Laboratories.Enums;
using Dapper;
using Infrastructure;
using Infrastructure.Database.Connection.Contracts;
using Infrastructure.Database.Connection.Partial;
using Infrastructure.Database.Migrations.Contracts;
using Infrastructure.Database.Options;
using Infrastructure.Exceptions;
using Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Npgsql;
using Xunit;

namespace Api.Tests;

public sealed class LaboratoryApiTests : IAsyncLifetime
{
    private const string TeacherRoute = "/public/api/v1/teacher/laboratories";
    private const string StudentRoute = "/public/api/v1/laboratories";
    private const string CorrectFlag = "FLAG{laboratory-test}";
    private const int ReportSizeLimit = 10 * 1024 * 1024;

    private readonly Guid _teacher = Guid.NewGuid();
    private readonly Guid _student = Guid.NewGuid();
    private readonly Guid _classmate = Guid.NewGuid();
    private readonly Guid _otherStudent = Guid.NewGuid();
    private readonly Guid _group = Guid.NewGuid();
    private readonly Guid _otherGroup = Guid.NewGuid();
    private readonly string _schema = "lab_tests_" + Guid.NewGuid().ToString("N");
    private readonly Mock<ILaboratoryReportFileStorage> _storage = new(MockBehavior.Strict);
    private NpgsqlConnection? _admin;
    private bool _schemaCreated;
    private AuthTestHost _host = null!;

    public async Task InitializeAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable(PostgresFactAttribute.ConnectionVariable)
            ?? throw new InvalidOperationException($"Set {PostgresFactAttribute.ConnectionVariable}.");
        _admin = new NpgsqlConnection(connectionString);
        await _admin.OpenAsync();
        await ExecuteAdminAsync($"CREATE SCHEMA {_schema}");
        _schemaCreated = true;

        var settings = new NpgsqlConnectionStringBuilder(connectionString) { SearchPath = _schema, Pooling = false };
        var database = new PostgresConnection(Options.Create(new PostgresOptions
        {
            ConnectionString = settings.ConnectionString
        }));
        try
        {
            var services = new ServiceCollection();
            services.AddInfrastructure();
            services.AddSingleton<IAsyncDbConnection>(database);
            await using var provider = services.BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            foreach (var migration in scope.ServiceProvider.GetServices<IDatabaseMigration>()
                         .OrderBy(migration => migration.Id.Split('_')[^1], StringComparer.Ordinal))
            {
                await migration.MigrateUp(default);
            }

            await database.ExecuteAsync("""
                INSERT INTO users (id, email, password, full_name, role, is_active,
                                   must_change_password, created_at, updated_at)
                VALUES (@Teacher, 'teacher@example.com', 'unused', 'Teacher', 1, true, false, now(), now()),
                       (@Student, 'student@example.com', 'unused', 'Student', 0, true, false, now(), now()),
                       (@Classmate, 'classmate@example.com', 'unused', 'Classmate', 0, true, false, now(), now()),
                       (@OtherStudent, 'other@example.com', 'unused', 'Other student', 0, true, false, now(), now());
                INSERT INTO groups (id, name, created_at)
                VALUES (@AssignedGroup, 'Assigned', now()), (@OtherGroup, 'Other', now());
                INSERT INTO teacher_groups (teacher_id, group_id, added_at_utc)
                VALUES (@Teacher, @AssignedGroup, now());
                INSERT INTO user_groups (user_id, group_id)
                VALUES (@Student, @AssignedGroup), (@Classmate, @AssignedGroup), (@OtherStudent, @OtherGroup);
                """, new
                {
                    Teacher = _teacher,
                    Student = _student,
                    Classmate = _classmate,
                    OtherStudent = _otherStudent,
                    AssignedGroup = _group,
                    OtherGroup = _otherGroup
                }, default);

            _host = new AuthTestHost(hostServices =>
            {
                hostServices.AddScoped<ILaboratoryRepository, LaboratoryRepository>();
                hostServices.AddScoped<IGroupRepository, GroupRepository>();
                hostServices.AddSingleton<IAsyncDbConnection>(database);
                hostServices.AddSingleton(_storage.Object);
                hostServices.AddSingleton(Mock.Of<IPostRepository>());
                hostServices.AddSingleton<ILaboratoryFlagHashService, LaboratoryFlagHashService>();
                // Зависимости LaboratoryService после CB-18/CB-19: проверка флага по режиму и лимит попыток
                hostServices.AddScoped<LaboratoryFlagVerifier>();
                hostServices.AddScoped<PersonalLaboratoryFlagVerifier>();
                hostServices.AddScoped<ILaboratoryFlagVerifier, LaboratoryFlagModeVerifier>();
                hostServices.AddSingleton<IPersonalFlagService, PersonalFlagService>();
                hostServices.AddSingleton<IFlagAttemptLimiter, FlagAttemptLimiter>();
                hostServices.AddScoped<ILaboratoryService, LaboratoryService>();
                hostServices.AddScoped<ILaboratoryReportUploadRequestFactory, LaboratoryReportUploadRequestFactory>();
            });
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    [PostgresFact]
    public async Task Teacher_creates_laboratory_with_deadline_hints_and_assigned_group()
    {
        var deadline = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddDays(7).ToUnixTimeSeconds());
        var request = NewLaboratory() with { DeadlineAtUtc = deadline.ToOffset(TimeSpan.FromHours(5)) };
        var id = await CreateLaboratoryAsync(request);

        using var teacherResponse = await SendAsync(HttpMethod.Get, $"{TeacherRoute}/{id}", _teacher, "teacher");
        var teacherDetails = await ReadOkAsync<GetTeacherLaboratoryDetailsResponse>(teacherResponse);
        Assert.Equal(request.Title, teacherDetails.Title);
        Assert.Equal(id, teacherDetails.Id);
        Assert.True(teacherDetails.HasExpectedFlag);
        Assert.True(teacherDetails.IsPublished);
        Assert.True(teacherDetails.RestrictToGroups);
        Assert.Equal(_group, Assert.Single(teacherDetails.GroupIds));
        Assert.Equal(deadline, teacherDetails.DeadlineAtUtc);
        Assert.Equal(request.Hints.Single().Text, Assert.Single(teacherDetails.Hints).Text);

        var studentDetails = await GetStudentDetailsAsync(id);
        Assert.Equal(deadline, studentDetails.DeadlineAtUtc);
        var hint = Assert.Single(studentDetails.Hints);
        Assert.False(hint.IsOpened);
        Assert.Null(hint.Text);

        using var outsiderResponse = await SendAsync(HttpMethod.Get, $"{StudentRoute}/{id}", _otherStudent, "student");
        await AssertErrorAsync(outsiderResponse, HttpStatusCode.NotFound, ErrorCodes.LaboratoryNotFound);
        using var outsiderHint = await SendAsync(HttpMethod.Post, $"{StudentRoute}/{id}/hints/{hint.Id}/open",
            _otherStudent, "student");
        await AssertErrorAsync(outsiderHint, HttpStatusCode.NotFound, ErrorCodes.LaboratoryNotFound);
        using var outsiderFlag = await SendAsync(HttpMethod.Post, $"{StudentRoute}/{id}/flag", _otherStudent, "student",
            JsonContent.Create(new SubmitLaboratoryFlagRequest { Flag = CorrectFlag }));
        await AssertErrorAsync(outsiderFlag, HttpStatusCode.NotFound, ErrorCodes.LaboratoryNotFound);
    }

    [PostgresFact]
    public async Task Draft_is_visible_to_its_teacher_before_students_can_access_it()
    {
        var id = await CreateLaboratoryAsync(NewLaboratory() with { IsPublished = false });

        using var teacherResponse = await SendAsync(HttpMethod.Get, $"{TeacherRoute}/{id}", _teacher, "teacher");
        var draft = await ReadOkAsync<GetTeacherLaboratoryDetailsResponse>(teacherResponse);
        Assert.False(draft.IsPublished);

        using var studentResponse = await SendAsync(HttpMethod.Get, $"{StudentRoute}/{id}", _student, "student");
        await AssertErrorAsync(studentResponse, HttpStatusCode.NotFound, ErrorCodes.LaboratoryNotFound);
    }

    [PostgresFact]
    public async Task Creation_rejects_invalid_title_missing_flag_duplicate_hints_and_foreign_group()
    {
        var request = NewLaboratory();
        var hint = request.Hints.Single();
        var cases = new[]
        {
            (request with { Title = " " }, HttpStatusCode.BadRequest, ErrorCodes.LaboratoryTitleRequired),
            (request with { Title = new string('t', 256) }, HttpStatusCode.BadRequest, ErrorCodes.LaboratoryTitleTooLong),
            (request with { MaxPoints = 0 }, HttpStatusCode.BadRequest, ErrorCodes.LaboratoryMaxPointsInvalid),
            (request with { ExpectedFlag = null }, HttpStatusCode.BadRequest, ErrorCodes.LaboratoryExpectedFlagRequired),
            (request with { Hints = [hint, hint] }, HttpStatusCode.BadRequest, ErrorCodes.LaboratoryHintOrderDuplicate),
            (request with { Hints = [hint with { OrderNumber = 0 }] }, HttpStatusCode.BadRequest, ErrorCodes.LaboratoryHintOrderInvalid),
            (request with { Hints = [hint with { PenaltyPoints = -1 }] }, HttpStatusCode.BadRequest, ErrorCodes.LaboratoryHintPenaltyInvalid),
            (request with { GroupIds = [_otherGroup] }, HttpStatusCode.Forbidden, ErrorCodes.LaboratoryGroupsForbidden)
        };

        foreach (var (body, status, code) in cases)
        {
            using var response = await SendAsync(HttpMethod.Post, TeacherRoute, _teacher, "teacher", JsonContent.Create(body));
            await AssertErrorAsync(response, status, code);
        }

        using var forbidden = await SendAsync(HttpMethod.Post, TeacherRoute, _student, "student", JsonContent.Create(request));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using var listResponse = await SendAsync(HttpMethod.Get, TeacherRoute, _teacher, "teacher");
        var list = await ReadOkAsync<PagedResultDto<TeacherLaboratoryListItemDto>>(listResponse);
        Assert.Empty(list.Items);
    }

    [PostgresFact]
    public async Task Assigning_a_public_laboratory_to_a_group_keeps_outsiders_out_without_losing_member_progress()
    {
        var id = await CreateLaboratoryAsync(NewLaboratory() with { GroupIds = [] });
        // L-22: работа «для всех групп» не открывается студенту группы, которую автор не ведёт, — ни до назначения, ни после
        using var outsiderBefore = await SendAsync(HttpMethod.Get, $"{StudentRoute}/{id}", _otherStudent, "student");
        await AssertErrorAsync(outsiderBefore, HttpStatusCode.NotFound, ErrorCodes.LaboratoryNotFound);

        using var submittedResponse = await SubmitFlagAsync(id, CorrectFlag);
        Assert.True((await ReadOkAsync<SubmitLaboratoryFlagResponse>(submittedResponse)).IsCorrect);

        var update = new UpdateLaboratoryRequest
        {
            Title = "Assigned laboratory",
            Description = "Laboratory instructions",
            Block = "Tests",
            Difficulty = LaboratoryDifficulty.Easy,
            MaxPoints = 10,
            IsPublished = true,
            HasFlag = true,
            GroupIds = [_group]
        };
        using var updated = await SendAsync(HttpMethod.Put, $"{TeacherRoute}/{id}", _teacher, "teacher",
            JsonContent.Create(update));
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        using var outsiderAfter = await SendAsync(HttpMethod.Get, $"{StudentRoute}/{id}", _otherStudent, "student");
        await AssertErrorAsync(outsiderAfter, HttpStatusCode.NotFound, ErrorCodes.LaboratoryNotFound);
        var memberDetails = await GetStudentDetailsAsync(id);
        Assert.Equal(update.Title, memberDetails.Title);
        Assert.True(memberDetails.FlagAlreadySubmitted);
        Assert.Equal(10, memberDetails.EarnedPoints);

        using var classmateResponse = await SendAsync(HttpMethod.Post, $"{StudentRoute}/{id}/flag", _classmate, "student",
            JsonContent.Create(new SubmitLaboratoryFlagRequest { Flag = CorrectFlag }));
        Assert.True((await ReadOkAsync<SubmitLaboratoryFlagResponse>(classmateResponse)).IsCorrect);
    }

    [PostgresFact]
    public async Task Report_upload_respects_the_deadline_before_saving_a_file()
    {
        var past = await CreateLaboratoryAsync(NewLaboratory() with { DeadlineAtUtc = DateTimeOffset.UtcNow.AddDays(-1) });
        var future = await CreateLaboratoryAsync(NewLaboratory() with { DeadlineAtUtc = DateTimeOffset.UtcNow.AddDays(1) });
        var noDeadline = await CreateLaboratoryAsync(NewLaboratory());
        _storage.Setup(storage => storage.SaveAsync(It.IsAny<UploadLaboratoryReportFileDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((UploadLaboratoryReportFileDto file, CancellationToken _) =>
                new SavedLaboratoryReportFileDto($"test/{Guid.NewGuid():N}", file.FileName, file.ContentType, file.Length));

        using var expired = await UploadReportAsync(past);
        await AssertErrorAsync(expired, HttpStatusCode.Conflict, ErrorCodes.LaboratoryReportDeadlineExpired);
        _storage.Verify(storage => storage.SaveAsync(It.IsAny<UploadLaboratoryReportFileDto>(), It.IsAny<CancellationToken>()),
            Times.Never);
        using var expiredReport = await SendAsync(HttpMethod.Get, $"{StudentRoute}/{past}/reports/my", _student, "student");
        await AssertErrorAsync(expiredReport, HttpStatusCode.NotFound, ErrorCodes.LaboratoryReportNotFound);

        foreach (var id in new[] { future, noDeadline })
        {
            using var response = await UploadReportAsync(id);
            var report = await ReadOkAsync<UploadLaboratoryReportResponse>(response);
            Assert.Equal(1, report.VersionNumber);
            Assert.Equal(LaboratoryReportStatus.Submitted, report.Status);
            Assert.Equal("report.pdf", report.FileName);

            using var savedResponse = await SendAsync(HttpMethod.Get, $"{StudentRoute}/{id}/reports/my", _student, "student");
            var saved = await ReadOkAsync<GetMyLaboratoryReportResponse>(savedResponse);
            var version = Assert.Single(saved.Versions);
            Assert.Equal(report.ReportId, saved.ReportId);
            Assert.Equal(report.VersionId, version.VersionId);
            Assert.Equal(report.VersionNumber, version.VersionNumber);
            Assert.Equal(report.FileName, version.OriginalFileName);
        }

        _storage.Verify(storage => storage.SaveAsync(It.IsAny<UploadLaboratoryReportFileDto>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }

    [PostgresFact]
    public async Task Invalid_report_files_are_rejected_without_storage_or_report_metadata()
    {
        var id = await CreateLaboratoryAsync(NewLaboratory());
        var cases = new[]
        {
            (0, "report.pdf", "application/pdf", HttpStatusCode.BadRequest, ErrorCodes.LaboratoryReportFileRequired),
            (ReportSizeLimit + 1, "report.pdf", "application/pdf", HttpStatusCode.RequestEntityTooLarge, ErrorCodes.LaboratoryReportFileTooLarge),
            (1, "report.txt", "application/pdf", HttpStatusCode.BadRequest, ErrorCodes.LaboratoryReportInvalidFileType),
            (1, "report.pdf", "text/plain", HttpStatusCode.BadRequest, ErrorCodes.LaboratoryReportInvalidFileType)
        };
        foreach (var (size, name, mimeType, status, code) in cases)
        {
            using var response = await UploadReportAsync(id, new byte[size], name, mimeType);
            await AssertErrorAsync(response, status, code);
        }

        _storage.VerifyNoOtherCalls();
        using var report = await SendAsync(HttpMethod.Get, $"{StudentRoute}/{id}/reports/my", _student, "student");
        await AssertErrorAsync(report, HttpStatusCode.NotFound, ErrorCodes.LaboratoryReportNotFound);
    }

    [PostgresFact]
    public async Task Opening_hint_reveals_text_and_charges_penalty_only_once()
    {
        var request = NewLaboratory();
        var id = await CreateLaboratoryAsync(request);
        var hint = Assert.Single((await GetStudentDetailsAsync(id)).Hints);
        Assert.Null(hint.Text);

        using var unknown = await SendAsync(HttpMethod.Post, $"{StudentRoute}/{id}/hints/{Guid.NewGuid()}/open",
            _student, "student");
        await AssertErrorAsync(unknown, HttpStatusCode.NotFound, ErrorCodes.LaboratoryHintNotFound);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var response = await SendAsync(HttpMethod.Post, $"{StudentRoute}/{id}/hints/{hint.Id}/open",
                _student, "student");
            var opened = await ReadOkAsync<OpenLaboratoryHintResponse>(response);
            Assert.Equal(hint.Id, opened.HintId);
            Assert.Equal(request.Hints.Single().Text, opened.Text);
            Assert.Equal(3, opened.TotalPenaltyPoints);
            Assert.Equal(7, opened.AvailablePoints);
        }

        var savedHint = Assert.Single((await GetStudentDetailsAsync(id)).Hints);
        Assert.True(savedHint.IsOpened);
        Assert.Equal(request.Hints.Single().Text, savedHint.Text);
    }

    [PostgresFact]
    public async Task A_hint_from_a_different_laboratory_cannot_be_opened_against_this_laboratory()
    {
        var firstId = await CreateLaboratoryAsync(NewLaboratory());
        var secondId = await CreateLaboratoryAsync(NewLaboratory());
        var secondHint = Assert.Single((await GetStudentDetailsAsync(secondId)).Hints);

        using var mismatched = await SendAsync(HttpMethod.Post, $"{StudentRoute}/{firstId}/hints/{secondHint.Id}/open",
            _student, "student");
        await AssertErrorAsync(mismatched, HttpStatusCode.NotFound, ErrorCodes.LaboratoryHintNotFound);
        Assert.False(Assert.Single((await GetStudentDetailsAsync(firstId)).Hints).IsOpened);
        Assert.False(Assert.Single((await GetStudentDetailsAsync(secondId)).Hints).IsOpened);
    }

    [PostgresFact]
    public async Task Concurrent_requests_open_the_same_hint_with_one_penalty()
    {
        var id = await CreateLaboratoryAsync(NewLaboratory());
        var hint = Assert.Single((await GetStudentDetailsAsync(id)).Hints);

        async Task<OpenLaboratoryHintResponse> OpenHint()
        {
            using var response = await SendAsync(HttpMethod.Post, $"{StudentRoute}/{id}/hints/{hint.Id}/open",
                _student, "student");
            return await ReadOkAsync<OpenLaboratoryHintResponse>(response);
        }

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => OpenHint()));
        Assert.All(results, result =>
        {
            Assert.Equal(3, result.TotalPenaltyPoints);
            Assert.Equal(7, result.AvailablePoints);
        });
        Assert.True(Assert.Single((await GetStudentDetailsAsync(id)).Hints).IsOpened);
    }

    [PostgresFact]
    public async Task Stacked_hint_penalties_stop_at_zero_points_and_do_not_affect_classmates()
    {
        var id = await CreateLaboratoryAsync(NewLaboratory() with
        {
            Hints =
            [
                new LaboratoryHintInputDto { OrderNumber = 1, Text = "First hint", PenaltyPoints = 6 },
                new LaboratoryHintInputDto { OrderNumber = 2, Text = "Second hint", PenaltyPoints = 7 }
            ]
        });
        var hints = (await GetStudentDetailsAsync(id)).Hints.ToArray();
        Assert.Equal(new[] { 1, 2 }, hints.Select(hint => hint.OrderNumber));

        using var firstResponse = await SendAsync(HttpMethod.Post, $"{StudentRoute}/{id}/hints/{hints[0].Id}/open",
            _student, "student");
        var first = await ReadOkAsync<OpenLaboratoryHintResponse>(firstResponse);
        Assert.Equal(6, first.TotalPenaltyPoints);
        Assert.Equal(4, first.AvailablePoints);

        using var secondResponse = await SendAsync(HttpMethod.Post, $"{StudentRoute}/{id}/hints/{hints[1].Id}/open",
            _student, "student");
        var second = await ReadOkAsync<OpenLaboratoryHintResponse>(secondResponse);
        Assert.Equal(13, second.TotalPenaltyPoints);
        Assert.Equal(0, second.AvailablePoints);

        using var acceptedResponse = await SubmitFlagAsync(id, CorrectFlag);
        var accepted = await ReadOkAsync<SubmitLaboratoryFlagResponse>(acceptedResponse);
        Assert.True(accepted.IsCorrect);
        Assert.Equal(0, accepted.EarnedPoints);

        using var classmateResponse = await SendAsync(HttpMethod.Get, $"{StudentRoute}/{id}", _classmate, "student");
        var classmate = await ReadOkAsync<GetLaboratoryDetailsResponse>(classmateResponse);
        Assert.False(classmate.FlagAlreadySubmitted);
        Assert.Equal(2, classmate.Hints.Count);
        Assert.All(classmate.Hints, hint =>
        {
            Assert.False(hint.IsOpened);
            Assert.Null(hint.Text);
        });
    }

    [PostgresFact]
    public async Task Correct_flag_completes_laboratory_and_retries_do_not_increase_points()
    {
        var id = await CreateLaboratoryAsync(NewLaboratory());
        var hint = Assert.Single((await GetStudentDetailsAsync(id)).Hints);
        using var hintResponse = await SendAsync(HttpMethod.Post, $"{StudentRoute}/{id}/hints/{hint.Id}/open",
            _student, "student");
        await ReadOkAsync<OpenLaboratoryHintResponse>(hintResponse);

        using var wrongResponse = await SubmitFlagAsync(id, "FLAG{wrong}");
        var wrong = await ReadOkAsync<SubmitLaboratoryFlagResponse>(wrongResponse);
        Assert.False(wrong.IsCorrect);
        Assert.Equal(0, wrong.EarnedPoints);
        Assert.False((await GetStudentDetailsAsync(id)).FlagAlreadySubmitted);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var response = await SubmitFlagAsync(id, CorrectFlag);
            var correct = await ReadOkAsync<SubmitLaboratoryFlagResponse>(response);
            Assert.True(correct.IsCorrect);
            Assert.Equal(7, correct.EarnedPoints);

            using var progressResponse = await SendAsync(HttpMethod.Get, $"{StudentRoute}/progress/my", _student, "student");
            var progress = await ReadOkAsync<GetMyProgressResponse>(progressResponse);
            Assert.Equal(1, progress.CompletedLaboratories);
            Assert.Equal(7, progress.EarnedPoints);
        }

        Assert.True((await GetStudentDetailsAsync(id)).FlagAlreadySubmitted);
    }

    [PostgresFact]
    public async Task Flag_submission_rejects_empty_oversized_and_disabled_flags()
    {
        var id = await CreateLaboratoryAsync(NewLaboratory());
        using var empty = await SubmitFlagAsync(id, " ");
        await AssertErrorAsync(empty, HttpStatusCode.BadRequest, ErrorCodes.LaboratoryFlagRequired);
        using var oversized = await SubmitFlagAsync(id, new string('x', 501));
        await AssertErrorAsync(oversized, HttpStatusCode.BadRequest, ErrorCodes.LaboratoryFlagTooLong);

        var disabled = await CreateLaboratoryAsync(NewLaboratory() with { HasFlag = false, ExpectedFlag = null });
        using var disabledFlag = await SubmitFlagAsync(disabled, CorrectFlag);
        await AssertErrorAsync(disabledFlag, HttpStatusCode.Conflict, ErrorCodes.LaboratoryFlagDisabled);
    }

    [PostgresFact]
    public async Task Flag_at_length_limit_is_accepted_and_attempts_store_only_hash_and_mask()
    {
        var expectedFlag = "AB" + new string('x', 494) + "YZ";
        var id = await CreateLaboratoryAsync(NewLaboratory() with { ExpectedFlag = expectedFlag });
        var submittedFlag = $" {expectedFlag} ";
        Assert.Equal(500, submittedFlag.Length);

        using var correctResponse = await SubmitFlagAsync(id, submittedFlag);
        Assert.True((await ReadOkAsync<SubmitLaboratoryFlagResponse>(correctResponse)).IsCorrect);
        using var wrongResponse = await SubmitFlagAsync(id, expectedFlag.ToLowerInvariant());
        Assert.False((await ReadOkAsync<SubmitLaboratoryFlagResponse>(wrongResponse)).IsCorrect);
        using var invalidResponse = await SubmitFlagAsync(id, submittedFlag + " ");
        await AssertErrorAsync(invalidResponse, HttpStatusCode.BadRequest, ErrorCodes.LaboratoryFlagTooLong);

        var details = await GetStudentDetailsAsync(id);
        Assert.True(details.FlagAlreadySubmitted);
        Assert.Equal(10, details.EarnedPoints);

        var attempts = (await _admin!.QueryAsync<(string Hash, string Mask, bool IsCorrect)>($"""
            SELECT submitted_flag_hash, submitted_flag_masked, is_correct
            FROM {_schema}.laboratory_flag_attempts
            WHERE laboratory_work_id = @Id AND student_id = @Student
            """, new { Id = id, Student = _student })).ToArray();
        Assert.Equal(2, attempts.Length);
        var accepted = Assert.Single(attempts, attempt => attempt.IsCorrect);
        var rejected = Assert.Single(attempts, attempt => !attempt.IsCorrect);
        Assert.Equal("AB***YZ", accepted.Mask);
        Assert.Equal("ab***yz", rejected.Mask);
        Assert.Matches("^[a-f0-9]{64}$", accepted.Hash);
        Assert.Matches("^[a-f0-9]{64}$", rejected.Hash);
        Assert.NotEqual(accepted.Hash, rejected.Hash);
    }

    private CreateLaboratoryRequest NewLaboratory() => new()
    {
        Title = "Test laboratory",
        Description = "Laboratory instructions",
        Block = "Tests",
        Difficulty = LaboratoryDifficulty.Easy,
        MaxPoints = 10,
        IsPublished = true,
        HasFlag = true,
        ExpectedFlag = CorrectFlag,
        GroupIds = [_group],
        Hints = [new LaboratoryHintInputDto { OrderNumber = 1, Text = "Test hint", PenaltyPoints = 3 }]
    };

    private async Task<Guid> CreateLaboratoryAsync(CreateLaboratoryRequest body)
    {
        using var response = await SendAsync(HttpMethod.Post, TeacherRoute, _teacher, "teacher", JsonContent.Create(body));
        var created = await ReadOkAsync<CreateLaboratoryResponse>(response);
        Assert.NotEqual(Guid.Empty, created.Id);
        return created.Id;
    }

    private async Task<GetLaboratoryDetailsResponse> GetStudentDetailsAsync(Guid id)
    {
        using var response = await SendAsync(HttpMethod.Get, $"{StudentRoute}/{id}", _student, "student");
        return await ReadOkAsync<GetLaboratoryDetailsResponse>(response);
    }

    private Task<HttpResponseMessage> SubmitFlagAsync(Guid id, string flag) =>
        SendAsync(HttpMethod.Post, $"{StudentRoute}/{id}/flag", _student, "student",
            JsonContent.Create(new SubmitLaboratoryFlagRequest { Flag = flag }));

    private Task<HttpResponseMessage> UploadReportAsync(Guid id) =>
        UploadReportAsync(id, Encoding.UTF8.GetBytes("%PDF-1.4\nTest report"), "report.pdf", "application/pdf");

    private Task<HttpResponseMessage> UploadReportAsync(Guid id, byte[] bytes, string fileName, string contentType)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", fileName);
        return SendAsync(HttpMethod.Post, $"{StudentRoute}/{id}/reports", _student, "student", form);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, Guid userId, string role,
        HttpContent? content = null)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _host.Token(role, userId: userId));
        return await _host.Client.SendAsync(request);
    }

    private static async Task<T> ReadOkAsync<T>(HttpResponseMessage response) where T : class
    {
        Assert.True(response.StatusCode == HttpStatusCode.OK,
            $"Expected HTTP 200, received {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return Assert.IsType<T>(await response.Content.ReadFromJsonAsync<T>());
    }

    private static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, error.GetProperty("code").GetString());
    }

    private async Task ExecuteAdminAsync(string sql)
    {
        await using var command = new NpgsqlCommand(sql, _admin);
        await command.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        _host?.Dispose();
        if (_admin is null)
        {
            return;
        }

        await using var connection = _admin;
        _admin = null;
        if (_schemaCreated)
        {
            await using var command = new NpgsqlCommand($"DROP SCHEMA {_schema} CASCADE", connection);
            await command.ExecuteNonQueryAsync();
        }
    }
}
