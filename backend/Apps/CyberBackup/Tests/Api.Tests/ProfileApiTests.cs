using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Api;
using Api.Controllers;
using Api.Extensions;
using Api.Mappings;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.UserProfiles;
using Application.Abstractions.Services.UserProfiles.Contracts;
using Application.DTO.Auth;
using AutoMapper;
using Domain.Repositories;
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
/// Собственный профиль через настоящий HTTP-конвейер, JWT, маппер и сервис профиля.
/// Репозиторий пользователей - словарь в памяти с двумя пользователями
/// </summary>
public sealed class ProfileApiTests : IDisposable
{
    private const string MePath = "/public/api/v1/user/me";

    private static readonly JwtOptions JwtSettings = new()
    {
        Issuer = "profile-api-tests",
        Audience = "profile-api-tests",
        SigningKey = "profile-api-tests-signing-key-at-least-32-bytes"
    };

    private static readonly Guid StudentId = Guid.NewGuid();
    private static readonly Guid OtherId = Guid.NewGuid();

    private readonly ConcurrentDictionary<Guid, UserModel> _users = new();
    private readonly Mock<IUserRepository> _repository = new();
    private readonly IHost _host;
    private readonly HttpClient _client;

    public ProfileApiTests()
    {
        _users[StudentId] = NewUser(StudentId, "student@example.com", "Иван Петров", UserRole.Student, about: null);
        _users[OtherId] = NewUser(OtherId, "other@example.com", "Мария Волкова", UserRole.Teacher, about: "Чужой текст");

        _repository.Setup(x => x.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => _users.TryGetValue(id, out var user) ? user : null);
        _repository.Setup(x => x.UpdateContactsAsync(
                It.IsAny<Guid>(), It.IsAny<PhoneNumber?>(), It.IsAny<string?>(), It.IsAny<string?>(),
                It.IsAny<string?>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, PhoneNumber? phone, string? telegram, string? vk, string? about,
                DateTimeOffset updatedAt, CancellationToken _) =>
            {
                if (!_users.TryGetValue(id, out var user))
                {
                    return false;
                }

                _users[id] = new UserModel(user.Id, user.Email, user.FullName, user.Password, user.Role, user.IsActive,
                    user.MustChangePassword, user.CreatedBy, user.CreatedAt, updatedAt, user.AvatarPath,
                    user.AvatarUpdatedAt, phone, telegram, vk, about);

                return true;
            });

        _host = new HostBuilder().ConfigureWebHost(web => web
            .UseTestServer()
            .UseEnvironment("Testing")
            .ConfigureServices(services =>
            {
                services.AddCyberControllers();
                services.AddControllers().AddApplicationPart(typeof(UserProfileController).Assembly);
                services.AddCyberDefaultCors();
                services.AddSingleton<IOptions<CyberCorsOptions>>(
                    Options.Create(new CyberCorsOptions { Origins = ["http://localhost"] }));
                services.AddHealthChecks();
                services.AddSignalR();
                services.AddHttpContextAccessor();
                services.AddSingleton<IOptions<JwtOptions>>(Options.Create(JwtSettings));
                services.AddCyberJwtAuthentication();
                services.AddScoped<IJwtService, JwtService>();
                services.AddSingleton<IMapper>(new MapperConfiguration(c => c.AddProfile<UserMapper>()).CreateMapper());
                services.AddSingleton(_repository.Object);
                services.AddSingleton(Mock.Of<INotificationRepository>());
                services.AddSingleton(Mock.Of<INotificationPushService>());
                services.AddScoped<IUserProfileService, UserProfileService>();
            })
            .Configure(app => new StartUp(
                    app.ApplicationServices.GetRequiredService<IWebHostEnvironment>(),
                    new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build())
                .Configure(app)))
            .Start();
        _client = _host.GetTestClient();
    }

    [Theory]
    [InlineData("student")]
    [InlineData("teacher")]
    [InlineData("admin")]
    [InlineData("superadmin")]
    public async Task Any_role_reads_its_own_profile_with_about(string role)
    {
        _users[StudentId] = NewUser(StudentId, "student@example.com", "Иван Петров", UserRole.Student, about: "Люблю CTF");

        using var response = await Send(HttpMethod.Get, StudentId, role);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await Json(response);
        Assert.Equal(StudentId, body.GetProperty("id").GetGuid());
        Assert.Equal("student@example.com", body.GetProperty("email").GetString());
        Assert.Equal("Люблю CTF", body.GetProperty("about").GetString());
        Assert.False(body.TryGetProperty("password", out _));
    }

    [Fact]
    public async Task Put_replaces_contacts_and_about_and_returns_normalized_profile()
    {
        using var response = await Send(HttpMethod.Put, StudentId, "student", new
        {
            phone = "+7 (900) 123-45-67",
            telegram = "@ivan_petrov",
            vk = "https://vk.com/ivan.petrov",
            about = "  Изучаю веб-уязвимости\r\nи форензику  "
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("+79001234567", body.GetProperty("phone").GetString());
        Assert.Equal("ivan_petrov", body.GetProperty("telegram").GetString());
        Assert.Equal("ivan.petrov", body.GetProperty("vk").GetString());
        Assert.Equal("Изучаю веб-уязвимости\nи форензику", body.GetProperty("about").GetString());
        Assert.Equal("Изучаю веб-уязвимости\nи форензику", _users[StudentId].About);
    }

    [Fact]
    public async Task Put_with_exactly_300_characters_is_accepted()
    {
        var about = new string('я', 300);

        using var response = await Send(HttpMethod.Put, StudentId, "student", new { about });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(about, _users[StudentId].About);
    }

    [Fact]
    public async Task Put_with_301_characters_is_rejected_with_field_code_and_nothing_changes()
    {
        _users[StudentId] = NewUser(StudentId, "student@example.com", "Иван Петров", UserRole.Student, about: "Прежний текст");

        using var response = await Send(HttpMethod.Put, StudentId, "student", new
        {
            phone = "9001234567",
            about = new string('я', 301)
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("profile.about_too_long", body.GetProperty("code").GetString());
        Assert.Equal("Прежний текст", _users[StudentId].About);
        Assert.Null(_users[StudentId].Phone);
        VerifyNoUpdate();
    }

    [Fact]
    public async Task Put_with_huge_about_is_rejected_by_request_validation()
    {
        using var response = await Send(HttpMethod.Put, StudentId, "student", new { about = new string('я', 2001) });

        // Тело ошибки модели задаёт StartUp.ConfigureServices, который этот хост не вызывает
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        VerifyNoUpdate();
    }

    [Fact]
    public async Task Put_with_control_characters_in_about_is_rejected()
    {
        using var response = await Send(HttpMethod.Put, StudentId, "student", new { about = "Текст\u0000" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("profile.about_invalid", (await Json(response)).GetProperty("code").GetString());
        VerifyNoUpdate();
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    public async Task Anonymous_request_is_unauthorized(string method)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), MePath)
        {
            Content = method == "PUT" ? JsonContent.Create(new { about = "x" }) : null
        };

        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        VerifyNoUpdate();
    }

    [Fact]
    public async Task Token_with_wrong_signature_is_unauthorized()
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, MePath) { Content = JsonContent.Create(new { about = "x" }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TokenFor(StudentId, "student")[..^4] + "AAAA");

        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        VerifyNoUpdate();
    }

    [Fact]
    public async Task Put_changes_only_the_caller_even_if_body_names_another_user()
    {
        using var response = await Send(HttpMethod.Put, StudentId, "student", new
        {
            id = OtherId,
            userId = OtherId,
            about = "Мой текст"
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(StudentId, (await Json(response)).GetProperty("id").GetGuid());
        Assert.Equal("Мой текст", _users[StudentId].About);
        Assert.Equal("Чужой текст", _users[OtherId].About);
        _repository.Verify(x => x.UpdateContactsAsync(
            OtherId, It.IsAny<PhoneNumber?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(),
            It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Get_returns_only_the_caller_profile()
    {
        using var response = await Send(HttpMethod.Get, OtherId, "teacher");

        var body = await Json(response);
        Assert.Equal(OtherId, body.GetProperty("id").GetGuid());
        Assert.Equal("Чужой текст", body.GetProperty("about").GetString());
        Assert.NotEqual("student@example.com", body.GetProperty("email").GetString());
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    public async Task Valid_token_of_a_deleted_user_gets_404_instead_of_500(string method)
    {
        var deletedId = Guid.NewGuid();

        using var response = await Send(new HttpMethod(method), deletedId, "student", method == "PUT" ? new { about = "x" } : null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("resource.not_found", (await Json(response)).GetProperty("code").GetString());
    }

    public void Dispose()
    {
        _client.Dispose();
        _host.Dispose();
    }

    private void VerifyNoUpdate() => _repository.Verify(x => x.UpdateContactsAsync(
        It.IsAny<Guid>(), It.IsAny<PhoneNumber?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(),
        It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);

    private async Task<HttpResponseMessage> Send(HttpMethod method, Guid userId, string role, object? body = null)
    {
        using var request = new HttpRequestMessage(method, MePath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TokenFor(userId, role));

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await _client.SendAsync(request);
    }

    private static string TokenFor(Guid userId, string role)
    {
        var jwt = new JwtService(Options.Create(JwtSettings), new HttpContextAccessor());

        return jwt.GenerateAccessToken(new TokenUserDataDto(userId, "tests", Guid.NewGuid(), [], [role])).AccessToken;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    private static UserModel NewUser(Guid id, string email, string name, UserRole role, string? about) => new(
        id, new Email(email), new FullName(name), new PasswordHash("hash"), role, true, false, null,
        DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, null, null, null, null, about);
}
