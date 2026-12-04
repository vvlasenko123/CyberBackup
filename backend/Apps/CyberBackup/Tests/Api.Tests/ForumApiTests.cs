using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Api;
using Api.Controllers;
using Api.Errors;
using Api.Extensions;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Forum;
using Application.Abstractions.Services.Forum.Contracts;
using Application.DTO.Forum;
using Application.DTO.Laboratories;
using Domain.User.Enums;
using Infrastructure.Auth.Options;
using Infrastructure.Auth.Services;
using Infrastructure.Core.Controllers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Moq;
using Security.Host.Cors;
using Security.Host.Cors.Options;
using Xunit;

namespace Api.Tests;

/// <summary>
/// CB-17: маршруты форума через настоящий конвейер (JWT, роли, rate limit, обработчик ошибок) и настоящий
/// ForumService. Хранилище — Moq: правила SQL проверяет backend/Tests/Forum.Checks на PostgreSQL
/// </summary>
public sealed class ForumApiTests : IDisposable
{
    private static readonly JwtOptions JwtSettings = new()
    {
        Issuer = "forum-tests", Audience = "forum-tests", SigningKey = new string('f', 64),
    };

    private static readonly Guid TopicId = Guid.NewGuid();
    private static readonly Guid ReplyId = Guid.NewGuid();

    private readonly Mock<IForumRepository> _forum = new();
    private readonly Mock<INotificationPushService> _push = new();
    private readonly IHost _host;
    private readonly HttpClient _client;

    public ForumApiTests()
    {
        _forum.Setup(x => x.GetTopicsAsync(It.IsAny<GetForumTopicsRequest>(), It.IsAny<string?>(), It.IsAny<ForumViewer>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((GetForumTopicsRequest r, string? _, ForumViewer _, CancellationToken _) =>
                new PagedResultDto<ForumTopicListItemDto>([], 0, r.Page, r.PageSize));
        _forum.Setup(x => x.GetTopicAsync(It.IsAny<Guid>(), It.IsAny<ForumViewer>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, ForumViewer v, CancellationToken _) => id == TopicId
                ? new ForumTopicDetailDto { Id = id, Title = "Тема", Body = "Текст", CanModerate = v.IsModerator }
                : null);
        _forum.Setup(x => x.CreateTopicAsync(It.IsAny<Guid>(), It.IsAny<CreateForumTopicRequest>(), It.IsAny<ForumViewer>(),
                It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _forum.Setup(x => x.CreateReplyAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CreateForumReplyRequest>(),
                It.IsAny<ForumViewer>(), It.IsAny<ForumNotificationText>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid topic, Guid _, CreateForumReplyRequest _, ForumViewer _, ForumNotificationText _, DateTimeOffset _,
                CancellationToken _) => new ForumReplyCreateResult(topic == TopicId, null, null, null));
        _forum.Setup(x => x.SetTopicHiddenAsync(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<ForumViewer>(),
                It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, bool _, ForumViewer _, DateTimeOffset _, CancellationToken _) => id == TopicId);
        _forum.Setup(x => x.DeleteTopicAsync(It.IsAny<Guid>(), It.IsAny<ForumViewer>(), It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, ForumViewer _, DateTimeOffset _, CancellationToken _) => id == TopicId);
        _forum.Setup(x => x.SetReplyHiddenAsync(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<ForumViewer>(),
                It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, bool _, ForumViewer _, DateTimeOffset _, CancellationToken _) => id == ReplyId);
        _forum.Setup(x => x.DeleteReplyAsync(It.IsAny<Guid>(), It.IsAny<ForumViewer>(), It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, ForumViewer _, DateTimeOffset _, CancellationToken _) => id == ReplyId);

        _host = new HostBuilder().ConfigureWebHost(web => web.UseTestServer().UseEnvironment("Testing")
            .ConfigureServices(services =>
            {
                services.AddCyberControllers();
                services.AddControllers().AddApplicationPart(typeof(ForumController).Assembly);
                services.AddCyberApiErrors();
                services.AddSingleton<IOptions<CyberCorsOptions>>(
                    Options.Create(new CyberCorsOptions { Origins = ["http://localhost"] }));
                services.AddCyberDefaultCors();
                services.AddHealthChecks();
                services.AddSignalR();
                services.AddHttpContextAccessor();
                services.AddSingleton<IOptions<JwtOptions>>(Options.Create(JwtSettings));
                services.AddCyberJwtAuthentication();
                services.AddCyberRateLimiting();
                services.AddScoped<IJwtService, JwtService>();
                services.AddSingleton(_forum.Object);
                services.AddSingleton(_push.Object);
                services.AddSingleton(TimeProvider.System);
                services.AddScoped<IForumService, ForumService>();
            })
            .Configure(app => new StartUp(
                    app.ApplicationServices.GetRequiredService<IWebHostEnvironment>(),
                    new ConfigurationBuilder().Build())
                .Configure(app)))
            .Start();
        _client = _host.GetTestClient();
    }

    [Fact]
    public async Task Anonymous_requests_are_rejected()
    {
        using var list = await Send(HttpMethod.Get, "/public/api/v1/forum/topics", null, Guid.NewGuid());
        using var create = await Send(HttpMethod.Post, "/public/api/v1/forum/topics", null, Guid.NewGuid(),
            new { title = "Тема", body = "Текст" });

        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, create.StatusCode);
        _forum.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("student", UserRole.Student)]
    [InlineData("teacher", UserRole.Teacher)]
    [InlineData("admin", UserRole.Admin)]
    [InlineData("superadmin", UserRole.SuperAdmin)]
    public async Task Every_role_reads_topics_and_replies_as_itself(string role, UserRole expected)
    {
        var caller = Guid.NewGuid();
        using var list = await Send(HttpMethod.Get,
            "/public/api/v1/forum/topics?page=0&pageSize=999&mine=true&status=Solved&search=100%25_x", role, caller);
        using var reply = await Send(HttpMethod.Post, $"/public/api/v1/forum/topics/{TopicId}/replies", role, caller,
            new { body = "Ответ" });

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
        _forum.Verify(x => x.GetTopicsAsync(
            It.Is<GetForumTopicsRequest>(r => r.Page == 1 && r.PageSize == 50 && r.Mine && r.Status == ForumTopicStatusFilter.Solved),
            @"%100\%\_x%",
            It.Is<ForumViewer>(v => v.UserId == caller && v.Role == expected),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Student_cannot_moderate()
    {
        var student = Guid.NewGuid();
        using var hideTopic = await Send(HttpMethod.Put, $"/public/api/v1/forum/topics/{TopicId}/hidden", "student", student,
            new { hidden = true });
        using var deleteTopic = await Send(HttpMethod.Delete, $"/public/api/v1/forum/topics/{TopicId}", "student", student);
        using var hideReply = await Send(HttpMethod.Put, $"/public/api/v1/forum/replies/{ReplyId}/hidden", "student", student,
            new { hidden = true });
        using var deleteReply = await Send(HttpMethod.Delete, $"/public/api/v1/forum/replies/{ReplyId}", "student", student);

        Assert.All([hideTopic, deleteTopic, hideReply, deleteReply],
            response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        _forum.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("teacher")]
    [InlineData("admin")]
    [InlineData("superadmin")]
    public async Task Staff_moderates_topics_and_replies(string role)
    {
        var moderator = Guid.NewGuid();
        using var hideTopic = await Send(HttpMethod.Put, $"/public/api/v1/forum/topics/{TopicId}/hidden", role, moderator,
            new { hidden = true });
        using var hideReply = await Send(HttpMethod.Put, $"/public/api/v1/forum/replies/{ReplyId}/hidden", role, moderator,
            new { hidden = false });
        using var deleteReply = await Send(HttpMethod.Delete, $"/public/api/v1/forum/replies/{ReplyId}", role, moderator);
        using var deleteTopic = await Send(HttpMethod.Delete, $"/public/api/v1/forum/topics/{TopicId}", role, moderator);
        using var missing = await Send(HttpMethod.Delete, $"/public/api/v1/forum/topics/{Guid.NewGuid()}", role, moderator);

        Assert.All([hideTopic, hideReply, deleteReply, deleteTopic],
            response => Assert.Equal(HttpStatusCode.NoContent, response.StatusCode));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("forum.topic_not_found", await Code(missing));
        _forum.Verify(x => x.SetTopicHiddenAsync(TopicId, true, It.Is<ForumViewer>(v => v.UserId == moderator && v.IsModerator),
            It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Foreign_hidden_or_missing_topic_is_not_found()
    {
        using var detail = await Send(HttpMethod.Get, $"/public/api/v1/forum/topics/{Guid.NewGuid()}", "student", Guid.NewGuid());
        using var reply = await Send(HttpMethod.Post, $"/public/api/v1/forum/topics/{Guid.NewGuid()}/replies", "student",
            Guid.NewGuid(), new { body = "Ответ" });

        Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);
        Assert.Equal("forum.topic_not_found", await Code(detail));
        Assert.Equal(HttpStatusCode.NotFound, reply.StatusCode);
    }

    [Fact]
    public async Task Accept_by_a_student_who_is_not_the_author_is_forbidden()
    {
        var student = Guid.NewGuid();
        _forum.Setup(x => x.AcceptReplyAsync(TopicId, ReplyId, It.Is<ForumViewer>(v => v.UserId == student),
                It.IsAny<ForumNotificationText>(), It.IsAny<ForumNotificationText>(), It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ForumAcceptResult(true, false, false, []));

        using var response = await Send(HttpMethod.Put, $"/public/api/v1/forum/topics/{TopicId}/accepted-reply", "student",
            student, new { replyId = ReplyId });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("forum.accept_forbidden", await Code(response));
        _push.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Accepted_reply_notifies_through_signalr()
    {
        var teacher = Guid.NewGuid();
        var author = Guid.NewGuid();
        _forum.Setup(x => x.AcceptReplyAsync(TopicId, ReplyId, It.Is<ForumViewer>(v => v.UserId == teacher && v.IsTeacher),
                It.IsAny<ForumNotificationText>(), It.IsAny<ForumNotificationText>(), It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ForumAcceptResult(true, true, true,
                [new ForumNotificationRecipient(Guid.NewGuid(), author, "Выбрано решение", "В вашей теме «Тема» отмечен ответ-решение")]));

        using var response = await Send(HttpMethod.Put, $"/public/api/v1/forum/topics/{TopicId}/accepted-reply", "teacher",
            teacher, new { replyId = ReplyId });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        _push.Verify(x => x.SendToUserAsync(author, It.Is<Application.DTO.Calendar.NotificationMessageDto>(
            m => m.Title == "Выбрано решение"), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Invalid_topic_is_a_field_level_400()
    {
        using var response = await Send(HttpMethod.Post, "/public/api/v1/forum/topics", "student", Guid.NewGuid(),
            new { title = "a", body = "Текст" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("forum.invalid", await Code(response));
    }

    [Fact]
    public async Task Topic_creation_is_rate_limited_per_user()
    {
        var spammer = Guid.NewGuid();
        for (var i = 0; i < ForumRateLimit.TopicPermitLimit; i++)
        {
            using var ok = await Send(HttpMethod.Post, "/public/api/v1/forum/topics", "student", spammer,
                new { title = $"Тема {i}", body = "Текст" });
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        using var limited = await Send(HttpMethod.Post, "/public/api/v1/forum/topics", "student", spammer,
            new { title = "Ещё тема", body = "Текст" });
        using var otherUser = await Send(HttpMethod.Post, "/public/api/v1/forum/topics", "student", Guid.NewGuid(),
            new { title = "Чужая тема", body = "Текст" });
        using var reading = await Send(HttpMethod.Get, "/public/api/v1/forum/topics", "student", spammer);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("forum.rate_limited", await Code(limited));
        Assert.NotNull(limited.Headers.RetryAfter);
        Assert.Equal(HttpStatusCode.OK, otherUser.StatusCode);
        Assert.Equal(HttpStatusCode.OK, reading.StatusCode);
    }

    [Fact]
    public async Task Replies_are_rate_limited_per_user()
    {
        var caller = Guid.NewGuid();
        for (var i = 0; i < ForumRateLimit.ReplyPermitLimit; i++)
        {
            using var ok = await Send(HttpMethod.Post, $"/public/api/v1/forum/topics/{TopicId}/replies", "teacher", caller,
                new { body = $"Ответ {i}" });
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        using var limited = await Send(HttpMethod.Post, $"/public/api/v1/forum/topics/{TopicId}/replies", "teacher", caller,
            new { body = "Лишний ответ" });

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("forum.rate_limited", await Code(limited));
    }

    [Fact]
    public async Task Private_questions_stay_private_next_to_the_forum()
    {
        using var studentReadsTeacherInbox = await Send(HttpMethod.Get, "/public/api/v1/teacher/questions", "student", Guid.NewGuid());
        using var teacherReadsStudentQuestions = await Send(HttpMethod.Get, "/public/api/v1/questions/my", "teacher", Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Forbidden, studentReadsTeacherInbox.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, teacherReadsStudentQuestions.StatusCode);
    }

    [Fact]
    public async Task Forum_errors_carry_a_trace_id_in_the_common_format()
    {
        var student = Guid.NewGuid();
        _forum.Setup(x => x.AcceptReplyAsync(TopicId, ReplyId, It.IsAny<ForumViewer>(), It.IsAny<ForumNotificationText>(),
                It.IsAny<ForumNotificationText>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ForumAcceptResult(true, false, false, []));

        using var missing = await Send(HttpMethod.Get, $"/public/api/v1/forum/topics/{Guid.NewGuid()}", "student", student);
        using var forbidden = await Send(HttpMethod.Put, $"/public/api/v1/forum/topics/{TopicId}/accepted-reply", "student",
            student, new { replyId = ReplyId });
        for (var i = 0; i < ForumRateLimit.TopicPermitLimit; i++)
        {
            using var ok = await Send(HttpMethod.Post, "/public/api/v1/forum/topics", "student", student,
                new { title = $"Тема {i}", body = "Текст" });
        }

        using var limited = await Send(HttpMethod.Post, "/public/api/v1/forum/topics", "student", student,
            new { title = "Ещё тема", body = "Текст" });

        foreach (var (response, status, code) in new[]
                 {
                     (missing, HttpStatusCode.NotFound, "forum.topic_not_found"),
                     (forbidden, HttpStatusCode.Forbidden, "forum.accept_forbidden"),
                     (limited, HttpStatusCode.TooManyRequests, "forum.rate_limited")
                 })
        {
            Assert.Equal(status, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(code, json.RootElement.GetProperty("code").GetString());
            Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("message").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("traceId").GetString()));
        }
    }

    private Task<HttpResponseMessage> Send(HttpMethod method, string url, string? role, Guid caller, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (role is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(role, caller));
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return _client.SendAsync(request);
    }

    private static async Task<string?> Code(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("code").GetString();
    }

    private static string Token(string role, Guid userId)
    {
        var now = DateTime.UtcNow;
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: JwtSettings.Issuer,
            audience: JwtSettings.Audience,
            claims: [new Claim("sub", userId.ToString()), new Claim("role", role)],
            notBefore: now.AddMinutes(-1),
            expires: now.AddMinutes(10),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtSettings.SigningKey)),
                SecurityAlgorithms.HmacSha256)));
    }

    public void Dispose()
    {
        _client.Dispose();
        _host.Dispose();
    }
}
