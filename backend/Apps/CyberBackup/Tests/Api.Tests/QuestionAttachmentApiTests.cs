using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Api;
using Api.Controllers;
using Api.Extensions;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Questions;
using Application.Abstractions.Services.Questions.Contracts;
using Application.DTO.Auth;
using Application.DTO.Questions;
using Domain.Questions.Enums;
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
/// Отправка сообщений с вложениями через настоящий HTTP-конвейер: лимиты и тип по содержимому до записи в хранилище,
/// закрытый и чужой вопрос, компенсация при частичном сбое и ключ идемпотентности.
/// </summary>
public sealed class QuestionAttachmentApiTests : IDisposable
{
    private static readonly Guid StudentId = Guid.NewGuid();
    private static readonly Guid TeacherId = Guid.NewGuid();
    private static readonly Guid QuestionId = Guid.NewGuid();
    private static readonly JwtOptions JwtSettings = new()
    {
        Issuer = "question-attachment-tests", Audience = "question-attachment-tests",
        SigningKey = "question-attachment-tests-signing-key-32-bytes"
    };

    private readonly Mock<IQuestionRepository> _questions = new();
    private readonly Mock<IQuestionAttachmentStorage> _storage = new();
    private readonly Mock<INotificationRepository> _notifications = new();
    private readonly List<string> _saved = [];
    private readonly List<string> _deleted = [];
    private ReplyToQuestionRequest? _written;
    private QuestionStatus _status = QuestionStatus.Open;
    private QuestionMessageWriteResult _writeResult = QuestionMessageWriteResult.Saved;
    private readonly IHost _host;
    private readonly HttpClient _client;

    public QuestionAttachmentApiTests()
    {
        _questions.Setup(x => x.GetQuestionDetailAsync(QuestionId, StudentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new QuestionDetailDto { Id = QuestionId, Status = _status });
        _questions.Setup(x => x.GetQuestionDetailForTeacherAsync(QuestionId, TeacherId, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new QuestionDetailDto { Id = QuestionId, Status = _status });
        _questions.Setup(x => x.SendStudentMessageAsync(QuestionId, StudentId, It.IsAny<ReplyToQuestionRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, Guid _, ReplyToQuestionRequest request, CancellationToken _) =>
            {
                _written = request;
                return _writeResult;
            });
        _questions.Setup(x => x.ReplyToQuestionAsync(QuestionId, TeacherId, false, It.IsAny<ReplyToQuestionRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, Guid _, bool _, ReplyToQuestionRequest request, CancellationToken _) =>
            {
                _written = request;
                return (_writeResult, StudentId);
            });
        _questions.Setup(x => x.GetTeacherIdsForStudentAsync(StudentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([TeacherId]);
        _storage.Setup(x => x.SaveAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback((string path, Stream _, long _, string _, CancellationToken _) => _saved.Add(path))
            .Returns(Task.CompletedTask);
        _storage.Setup(x => x.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback((string path, CancellationToken _) => _deleted.Add(path))
            .Returns(Task.CompletedTask);

        _host = new HostBuilder().ConfigureWebHost(web => web
            .UseTestServer()
            .UseEnvironment("Testing")
            .ConfigureServices(services =>
            {
                services.AddCyberControllers();
                services.AddControllers().AddApplicationPart(typeof(QuestionsController).Assembly);
                services.AddCyberDefaultCors();
                services.AddSingleton<IOptions<CyberCorsOptions>>(
                    Options.Create(new CyberCorsOptions { Origins = ["http://localhost"] }));
                services.AddHealthChecks();
                services.AddSignalR();
                services.AddHttpContextAccessor();
                services.AddSingleton<IOptions<JwtOptions>>(Options.Create(JwtSettings));
                services.AddCyberJwtAuthentication();
                services.AddScoped<IJwtService, JwtService>();
                services.AddSingleton(_questions.Object);
                services.AddSingleton(_storage.Object);
                services.AddSingleton(_notifications.Object);
                services.AddSingleton(Mock.Of<INotificationPushService>());
                services.AddScoped<IQuestionService, QuestionService>();
            })
            .Configure(app => new StartUp(
                    app.ApplicationServices.GetRequiredService<IWebHostEnvironment>(),
                    new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build())
                .Configure(app)))
            .Start();
        _client = _host.GetTestClient();
    }

    [Fact]
    public async Task Student_sends_supported_files_with_safe_names_and_canonical_types()
    {
        using var response = await Send("student", ("..\\..\\Скрин‮.png", Png), ("отчёт.DOCX", Docx()), ("a.pdf", Pdf));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, _saved.Count);
        Assert.All(_saved, path => Assert.StartsWith($"question-attachments/{QuestionId:N}/", path));
        Assert.Equal(["Скрин.png", "отчёт.DOCX", "a.pdf"], _written!.Attachments.Select(a => a.FileName));
        Assert.Equal(["image/png", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", "application/pdf"],
            _written.Attachments.Select(a => a.ContentType));
        Assert.Empty(_deleted);
    }

    [Fact]
    public async Task Teacher_reply_with_attachment_notifies_the_student()
    {
        using var response = await Send("teacher", ("answer.pdf", Pdf));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Single(_saved);
        _notifications.Verify(x => x.CreateAsync(It.IsAny<Domain.Calendar.NotificationModel>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("image.png")]
    [InlineData("doc.pdf")]
    [InlineData("doc.docx")]
    [InlineData("image.gif")]
    public async Task Renamed_file_is_rejected_before_storage(string fileName)
    {
        using var response = await Send("student", (fileName, Encoding.UTF8.GetBytes("<svg onload=alert(1)>")));

        await AssertError(response, HttpStatusCode.BadRequest, "question.invalid_file");
        Assert.Empty(_saved);
    }

    [Theory]
    [InlineData("vector.svg")]
    [InlineData("page.html")]
    [InlineData("legacy.doc")]
    [InlineData("noextension")]
    public async Task Unsupported_type_is_rejected(string fileName)
    {
        using var response = await Send("student", (fileName, Pdf));

        await AssertError(response, HttpStatusCode.BadRequest, "question.invalid_file");
        Assert.Empty(_saved);
    }

    [Fact]
    public async Task More_than_five_files_are_rejected_before_storage()
    {
        var files = Enumerable.Range(0, 6).Select(i => ($"f{i}.pdf", Pdf)).ToArray();

        using var response = await Send("student", files);

        await AssertError(response, HttpStatusCode.BadRequest, "question.invalid_file");
        Assert.Empty(_saved);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10 * 1024 * 1024 + 1)]
    public async Task Empty_or_oversized_file_is_rejected(int size)
    {
        var bytes = new byte[size];
        if (size > 0) Pdf.CopyTo(bytes, 0);

        using var response = await Send("student", ("big.pdf", bytes));

        await AssertError(response, HttpStatusCode.BadRequest, "question.invalid_file");
        Assert.Empty(_saved);
    }

    [Fact]
    public async Task File_of_exactly_ten_megabytes_is_accepted()
    {
        var bytes = new byte[10 * 1024 * 1024];
        Pdf.CopyTo(bytes, 0);

        using var response = await Send("student", ("max.pdf", bytes));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("student")]
    [InlineData("teacher")]
    public async Task Closed_question_accepts_no_new_attachments(string role)
    {
        _status = QuestionStatus.Closed;

        using var response = await Send(role, ("a.pdf", Pdf));

        await AssertError(response, HttpStatusCode.Conflict, "question.closed");
        Assert.Empty(_saved);
    }

    [Theory]
    [InlineData("student")]
    [InlineData("teacher")]
    public async Task Foreign_question_is_not_found_and_nothing_is_stored(string role)
    {
        using var response = await Send(role, [("a.pdf", Pdf)], userId: Guid.NewGuid());

        await AssertError(response, HttpStatusCode.NotFound, "question.not_found");
        Assert.Empty(_saved);
    }

    [Fact]
    public async Task Anonymous_and_wrong_role_are_rejected()
    {
        using var anonymous = await _client.PostAsync($"/public/api/v1/questions/{QuestionId}/message/attachments", Form([("a.pdf", Pdf)]));
        using var teacherOnStudentRoute = await Send("teacher", [("a.pdf", Pdf)], path: StudentPath);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, teacherOnStudentRoute.StatusCode);
        Assert.Empty(_saved);
    }

    [Fact]
    public async Task Failed_storage_write_removes_already_stored_files_and_writes_no_message()
    {
        var calls = 0;
        _storage.Setup(x => x.SaveAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string path, Stream _, long _, string _, CancellationToken _) =>
            {
                _saved.Add(path);
                return ++calls == 2 ? Task.FromException(new IOException("minio down")) : Task.CompletedTask;
            });

        using var response = await Send("student", ("a.pdf", Pdf), ("b.pdf", Pdf), ("c.pdf", Pdf));

        await AssertError(response, HttpStatusCode.InternalServerError, "server.internal_error");
        Assert.Equal(_saved, _deleted);
        Assert.Null(_written);
    }

    [Fact]
    public async Task Failed_message_write_removes_stored_files()
    {
        _questions.Setup(x => x.SendStudentMessageAsync(QuestionId, StudentId, It.IsAny<ReplyToQuestionRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException("db"));

        using var response = await Send("student", ("a.pdf", Pdf), ("b.png", Png));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(2, _deleted.Count);
        Assert.Equal(_saved, _deleted);
    }

    [Fact]
    public async Task Question_closed_between_check_and_write_removes_stored_files()
    {
        _writeResult = QuestionMessageWriteResult.NotFound;

        using var response = await Send("student", ("a.pdf", Pdf));

        await AssertError(response, HttpStatusCode.NotFound, "question.not_found");
        Assert.Equal(_saved, _deleted);
    }

    [Fact]
    public async Task Known_idempotency_key_is_a_successful_replay_without_upload()
    {
        _questions.Setup(x => x.IsMessageRequestKnownAsync(StudentId, "6f1c2b0e-key", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        using var response = await Send("student", [("a.pdf", Pdf)], key: "6f1c2b0e-key");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(_saved);
        Assert.Null(_written);
        _notifications.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Concurrent_duplicate_detected_in_transaction_removes_its_files_and_does_not_notify()
    {
        _writeResult = QuestionMessageWriteResult.Duplicate;

        using var response = await Send("student", [("a.pdf", Pdf)], key: "retry-1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("retry-1", _written!.IdempotencyKey);
        Assert.Equal(_saved, _deleted);
        _notifications.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Idempotency_key_of_a_text_message_is_passed_to_the_repository()
    {
        using var request = Authorized(HttpMethod.Post, $"/public/api/v1/teacher/questions/{QuestionId}/reply", "teacher");
        request.Headers.Add("Idempotency-Key", "text-1");
        request.Content = new StringContent("""{"content":"Ответ","idempotencyKey":"from-body"}""", Encoding.UTF8, "application/json");

        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text-1", _written!.IdempotencyKey);
    }

    [Theory]
    [InlineData("bad key")]
    [InlineData("ключ")]
    [InlineData("0123456789012345678901234567890123456789012345678901234567890123456789")]
    public async Task Malformed_idempotency_key_is_rejected(string key)
    {
        using var response = await Send("student", [("a.pdf", Pdf)], key: key);

        await AssertError(response, HttpStatusCode.BadRequest, "request.idempotency_key_invalid");
        Assert.Empty(_saved);
    }

    private const string StudentPath = "student";
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n%%EOF");
    private static readonly byte[] Png = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0];

    private static byte[] Docx() => ReportUploadSecurityTests.Zip("[Content_Types].xml", "word/document.xml");

    private Task<HttpResponseMessage> Send(string role, params (string Name, byte[] Bytes)[] files)
        => Send(role, files, null);

    private async Task<HttpResponseMessage> Send(string role, (string Name, byte[] Bytes)[] files,
        Guid? userId = null, string? key = null, string? path = null)
    {
        var route = (path ?? role) == "student"
            ? $"/public/api/v1/questions/{QuestionId}/message/attachments"
            : $"/public/api/v1/teacher/questions/{QuestionId}/reply/attachments";
        using var request = Authorized(HttpMethod.Post, route, role, userId);
        if (key is not null) request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        request.Content = Form(files);
        return await _client.SendAsync(request);
    }

    private static MultipartFormDataContent Form((string Name, byte[] Bytes)[] files)
    {
        var form = new MultipartFormDataContent { { new StringContent("Сообщение"), "content" } };
        foreach (var (name, bytes) in files)
        {
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            file.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data")
            {
                Name = "\"files\"", FileNameStar = name
            };
            form.Add(file);
        }

        return form;
    }

    private static HttpRequestMessage Authorized(HttpMethod method, string path, string role, Guid? userId = null)
    {
        var subject = userId ?? (role == "student" ? StudentId : TeacherId);
        var jwt = new JwtService(Options.Create(JwtSettings), new HttpContextAccessor());
        var token = jwt.GenerateAccessToken(new TokenUserDataDto(subject, "tests", Guid.NewGuid(), [], [role]));
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        return request;
    }

    private static async Task AssertError(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }

    public void Dispose()
    {
        _client.Dispose();
        _host.Dispose();
    }
}
