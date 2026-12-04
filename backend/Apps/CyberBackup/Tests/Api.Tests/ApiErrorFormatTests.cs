using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Api;
using Api.Controllers;
using Api.Errors;
using Api.Extensions;
using Api.Services.Laboratories;
using Application.Abstractions.Services.Auth;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.DTO.Laboratories;
using Domain.Repositories;
using Infrastructure.Auth.Options;
using Infrastructure.Auth.Services;
using Infrastructure.Core.Controllers;
using Infrastructure.Core.Controllers.Public;
using Infrastructure.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Moq;
using Security.Host.Cors;
using Security.Host.Cors.Options;
using Xunit;

namespace Api.Tests;

/// <summary>
/// Единый формат ошибок через настоящий Kestrel (лимит тела 1 МБ, как в проде), StartUp.Configure и AddCyberApiErrors:
/// каждый класс ошибки отдаёт { code, message, traceId }, без технических деталей, а детали уходят в журнал с тем же traceId
/// </summary>
public sealed class ApiErrorFormatTests : IAsyncLifetime
{
    private const string Probe = "/public/test/errors";
    private const string SecretDetail = "Host=db;Password=super-secret";
    private const string InvalidFieldMessage = "Некорректное значение";
    private const string ErrorsLogCategory = "Api.Errors";

    private static readonly JwtOptions JwtSettings = new()
    {
        Issuer = "api-errors-tests",
        Audience = "api-errors-tests",
        SigningKey = "api-errors-tests-signing-key-at-least-32-bytes"
    };

    private readonly Mock<ILaboratoryService> _laboratories = new();
    private readonly CapturingLoggerProvider _logs = new();
    private IHost _host = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _laboratories.Setup(x => x.UploadReportAsync(It.IsAny<Guid>(), It.IsAny<UploadLaboratoryReportFileDto>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, UploadLaboratoryReportFileDto file, CancellationToken _) =>
                new UploadLaboratoryReportResponse { FileName = file.FileName, FileSizeBytes = file.Length });

        _host = new HostBuilder()
            .ConfigureLogging(logging => logging.ClearProviders().AddProvider(_logs).SetMinimumLevel(LogLevel.Debug))
            .ConfigureWebHost(web => web
                .UseKestrel(options =>
                {
                    options.Listen(IPAddress.Loopback, 0);
                    options.Limits.MaxRequestBodySize = 1 * 1024 * 1024;
                })
                .UseEnvironment("Testing")
                .ConfigureServices(services =>
                {
                    services.AddCyberControllers();
                    services.AddControllers()
                        .AddApplicationPart(typeof(LaboratoriesController).Assembly)
                        .AddApplicationPart(typeof(ErrorProbeController).Assembly);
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
                    services.AddSingleton(_laboratories.Object);
                    services.AddSingleton<ILaboratoryReportUploadRequestFactory, LaboratoryReportUploadRequestFactory>();
                    services.AddSingleton(Mock.Of<ILaboratoryReportFileStorage>());
                    services.AddSingleton(Mock.Of<INotificationRepository>());
                    services.AddSingleton(Mock.Of<INotificationPushService>());
                })
                .Configure(app => new StartUp(
                        app.ApplicationServices.GetRequiredService<IWebHostEnvironment>(),
                        new ConfigurationBuilder().Build())
                    .Configure(app)))
            .Build();
        await _host.StartAsync();

        var address = _host.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>()!.Addresses.First();
        _client = new HttpClient { BaseAddress = new Uri(address) };
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _host.StopAsync();
        _host.Dispose();
    }

    [Fact]
    public async Task Validation_400_lists_field_errors_in_russian_without_framework_text()
    {
        using var response = await _client.PostAsync($"{Probe}/validate",
            new StringContent("""{"name":"","age":500}""", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await AssertErrorFormat(response, ErrorCodes.RequestInvalid);
        var errors = body.GetProperty("errors");
        Assert.Equal("Введите имя", errors.GetProperty("name")[0].GetString());
        // Сообщение атрибута по умолчанию — английское; клиенту уходит общий текст
        Assert.Equal(InvalidFieldMessage, errors.GetProperty("age")[0].GetString());
    }

    [Fact]
    public async Task Malformed_json_is_400_without_parser_details()
    {
        using var response = await _client.PostAsync($"{Probe}/validate",
            new StringContent("""{"name":"Иван","age":"много"}""", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("System.", raw);
        Assert.DoesNotContain("LineNumber", raw);
        Assert.DoesNotContain("BytePosition", raw);
        var body = JsonDocument.Parse(raw).RootElement;
        Assert.Equal(ErrorCodes.RequestInvalid, body.GetProperty("code").GetString());
        Assert.Equal(InvalidFieldMessage, body.GetProperty("errors").GetProperty("age")[0].GetString());
    }

    [Fact]
    public async Task Missing_token_is_401_auth_required()
    {
        using var response = await _client.GetAsync($"{Probe}/admin-only");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await AssertErrorFormat(response, ErrorCodes.AuthRequired);
    }

    [Fact]
    public async Task Invalid_token_is_401_auth_required_without_token_details()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Probe}/admin-only");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-jwt");

        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("IDX", raw);
        await AssertErrorFormat(response, ErrorCodes.AuthRequired);
    }

    [Fact]
    public async Task Wrong_role_is_403_access_forbidden()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Probe}/admin-only");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token("student"));

        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertErrorFormat(response, ErrorCodes.AccessForbidden);
    }

    [Theory]
    [InlineData(ErrorCodes.LaboratoryTitleRequired, HttpStatusCode.BadRequest)]
    [InlineData(ErrorCodes.AuthInvalidToken, HttpStatusCode.Unauthorized)]
    [InlineData(ErrorCodes.UserRoleForbidden, HttpStatusCode.Forbidden)]
    [InlineData(ErrorCodes.LaboratoryNotFound, HttpStatusCode.NotFound)]
    [InlineData(ErrorCodes.UserEmailTaken, HttpStatusCode.Conflict)]
    [InlineData(ErrorCodes.LaboratoryReportPendingReview, HttpStatusCode.Conflict)]
    [InlineData(ErrorCodes.LaboratoryReportFileTooLarge, HttpStatusCode.RequestEntityTooLarge)]
    // Ошибки аватара — CodedBadRequestException, всегда 400 (клиент различает их по коду)
    [InlineData("avatar.too_large", HttpStatusCode.BadRequest)]
    [InlineData("profile.phone_invalid", HttpStatusCode.BadRequest)]
    public async Task Coded_exception_maps_to_catalog_status_and_keeps_its_message(string code, HttpStatusCode status)
    {
        using var response = await _client.GetAsync($"{Probe}/coded/{code}");

        Assert.Equal(status, response.StatusCode);
        var body = await AssertErrorFormat(response, code);
        Assert.Equal("Понятное сообщение", body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Missing_resource_from_service_is_404_without_internal_text()
    {
        using var response = await _client.GetAsync($"{Probe}/key-not-found");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await AssertErrorFormat(response, ErrorCodes.ResourceNotFound);
        Assert.DoesNotContain("users", body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Unknown_route_is_404_resource_not_found()
    {
        using var response = await _client.GetAsync("/public/api/v1/no-such-route");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await AssertErrorFormat(response, ErrorCodes.ResourceNotFound);
    }

    [Fact]
    public async Task Wrong_method_is_405_and_wrong_content_type_is_415()
    {
        using var wrongMethod = await _client.DeleteAsync($"{Probe}/validate");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, wrongMethod.StatusCode);
        await AssertErrorFormat(wrongMethod, ErrorCodes.RequestMethodNotAllowed);

        using var wrongType = await _client.PostAsync($"{Probe}/validate", new StringContent("name=x", Encoding.UTF8, "text/plain"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, wrongType.StatusCode);
        await AssertErrorFormat(wrongType, ErrorCodes.RequestUnsupportedMediaType);
    }

    [Fact]
    public async Task Json_body_over_kestrel_limit_is_413()
    {
        var json = $$"""{"name":"{{new string('a', 1_200_000)}}","age":1}""";

        using var response = await _client.PostAsync($"{Probe}/validate", new StringContent(json, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        await AssertErrorFormat(response, ErrorCodes.RequestTooLarge);
    }

    [Fact]
    public async Task Report_of_two_megabytes_is_accepted_although_kestrel_default_is_one()
    {
        using var response = await UploadReport(2 * 1024 * 1024);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        _laboratories.Verify(x => x.UploadReportAsync(It.IsAny<Guid>(),
            It.Is<UploadLaboratoryReportFileDto>(file => file.Length == 2 * 1024 * 1024), It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task Report_request_over_upload_limit_is_413_not_400()
    {
        using var response = await UploadReport(12 * 1024 * 1024);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        await AssertErrorFormat(response, ErrorCodes.RequestTooLarge);
        _laboratories.Verify(x => x.UploadReportAsync(It.IsAny<Guid>(), It.IsAny<UploadLaboratoryReportFileDto>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Password_lockout_is_429_with_retry_fields_and_header()
    {
        using var response = await _client.GetAsync($"{Probe}/locked");

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("30", response.Headers.GetValues("Retry-After").Single());
        var body = await AssertErrorFormat(response, PasswordAttemptResponses.RateLimited);
        Assert.Equal(0, body.GetProperty("remainingAttempts").GetInt32());
        Assert.Equal(30, body.GetProperty("retryAfterSeconds").GetInt32());
        Assert.Equal(JsonValueKind.String, body.GetProperty("unlockAtUtc").ValueKind);
    }

    [Fact]
    public async Task Error_returned_by_controller_gets_trace_id_and_keeps_attempt_fields()
    {
        using var response = await _client.GetAsync($"{Probe}/wrong-password");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var body = await AssertErrorFormat(response, PasswordAttemptResponses.InvalidCredentials);
        Assert.Equal(4, body.GetProperty("remainingAttempts").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("retryAfterSeconds").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("unlockAtUtc").ValueKind);
    }

    [Fact]
    public async Task Unhandled_exception_is_500_without_details_and_logged_with_same_trace_id()
    {
        using var response = await _client.GetAsync($"{Probe}/crash");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(SecretDetail, raw);
        Assert.DoesNotContain("InvalidOperationException", raw);
        Assert.DoesNotContain(" at ", raw);
        var body = await AssertErrorFormat(response, ErrorCodes.ServerInternalError);
        var traceId = body.GetProperty("traceId").GetString()!;

        var entry = Assert.Single(_logs.Entries, e => e.Level == LogLevel.Error && e.Category == ErrorsLogCategory);
        Assert.Contains(traceId, entry.Message);
        Assert.Contains(SecretDetail, entry.Exception!.Message);
        // Стандартная запись ExceptionHandlerMiddleware без traceId не дублирует нашу
        Assert.DoesNotContain(_logs.Entries, e => e.Level == LogLevel.Error && e.Category != ErrorsLogCategory);
    }

    [Fact]
    public async Task Each_request_gets_its_own_trace_id()
    {
        using var first = await _client.GetAsync($"{Probe}/key-not-found");
        using var second = await _client.GetAsync($"{Probe}/key-not-found");

        var firstId = (await Json(first)).GetProperty("traceId").GetString();
        var secondId = (await Json(second)).GetProperty("traceId").GetString();
        Assert.NotEqual(firstId, secondId);
    }

    private async Task<HttpResponseMessage> UploadReport(int size)
    {
        using var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(new byte[size]);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        content.Add(file, "file", "report.pdf");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/public/api/v1/laboratories/{Guid.NewGuid()}/reports")
        {
            Content = content
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token("student"));
        // Сервер отвечает 413 по Content-Length до передачи тела, а не обрывает соединение посреди отправки
        request.Headers.ExpectContinue = true;

        return await _client.SendAsync(request);
    }

    private static async Task<JsonElement> AssertErrorFormat(HttpResponseMessage response, string code)
    {
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = await Json(response);
        Assert.Equal(code, body.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("message").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("traceId").GetString()));
        Assert.False(body.TryGetProperty("stackTrace", out _));
        Assert.False(body.TryGetProperty("exception", out _));

        return body;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private static string Token(string role)
    {
        var now = DateTime.UtcNow;
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: JwtSettings.Issuer,
            audience: JwtSettings.Audience,
            claims: [new Claim("sub", Guid.NewGuid().ToString()), new Claim("role", role)],
            notBefore: now.AddMinutes(-1),
            expires: now.AddHours(1),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtSettings.SigningKey)), SecurityAlgorithms.HmacSha256)));
    }
}

/// <summary>
/// Маршруты, которые бросают по одному исключению каждого класса
/// </summary>
[ApiController]
[Route("test/errors")]
public sealed class ErrorProbeController : PublicController
{
    [HttpPost("validate")]
    public IActionResult Validate([FromBody] ProbeRequest request) => Ok(request);

    [Authorize(Roles = "admin")]
    [HttpGet("admin-only")]
    public IActionResult AdminOnly() => Ok();

    [HttpGet("coded/{code}")]
    public IActionResult Coded(string code) => code.StartsWith("avatar.", StringComparison.Ordinal) ||
                                               code.StartsWith("profile.", StringComparison.Ordinal)
        ? throw new ProbeCodedException(code)
        : throw new BusinessException(code, "Понятное сообщение");

    [HttpGet("key-not-found")]
    public IActionResult KeyNotFound() => throw new KeyNotFoundException("row not found in users table");

    [HttpGet("locked")]
    public IActionResult Locked() => throw new PasswordAttemptsLimitedException(
        new PasswordAttemptResult(false, 0, DateTimeOffset.UtcNow.AddSeconds(30), 30));

    [HttpGet("wrong-password")]
    public IActionResult WrongPassword() => Unauthorized(PasswordAttemptResponses.Invalid(
        PasswordAttemptResponses.InvalidCredentials,
        new InvalidPasswordAttemptException("Неверная почта или пароль", new PasswordAttemptResult(true, 4, null, 0))));

    [HttpGet("crash")]
    public IActionResult Crash() => throw new InvalidOperationException("Connection failed: Host=db;Password=super-secret");
}

public sealed record ProbeRequest
{
    [Required(ErrorMessage = "Введите имя")]
    public string Name { get; init; } = string.Empty;

    [Range(0, 150)]
    public int Age { get; init; }
}

internal sealed class ProbeCodedException(string code) : Application.Abstractions.Services.CodedBadRequestException(code, "Понятное сообщение");

internal sealed record LogEntry(string Category, LogLevel Level, string Message, Exception? Exception);

internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<LogEntry> Entries { get; } = new();

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, Entries);

    public void Dispose()
    {
    }

    private sealed class CapturingLogger(string category, ConcurrentQueue<LogEntry> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            entries.Enqueue(new LogEntry(category, logLevel, formatter(state, exception), exception));
        }
    }
}
