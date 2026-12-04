using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api;
using Api.Controllers;
using Api.Extensions;
using Api.Mappings;
using Application.Abstractions.Services.Auth;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.UseCases.Auth.Contracts;
using Application.Abstractions.UseCases.Auth.Register;
using AutoMapper;
using Domain.Repositories;
using Domain.User;
using Domain.User.Enums;
using Infrastructure.Auth.Options;
using Infrastructure.Core.Controllers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moq;
using Security.Host.Cors;
using Security.Host.Cors.Options;
using Xunit;

namespace Api.Tests;

/// <summary>
/// POST /public/auth/register: роль всегда «студент», занятый адрес не отличается от свободного,
/// частота ограничена по IP.
/// </summary>
public sealed class RegisterTests : IDisposable
{
    private const string TakenEmail = "taken@example.com";

    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<IPasswordHashService> _hasher = new();
    private readonly List<UserModel> _created = [];
    private readonly Mock<IEmailConfirmationService> _confirmation = new();
    private readonly IHost _host;
    private readonly HttpClient _client;

    public RegisterTests()
    {
        _users.Setup(x => x.ExistsByEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string email, CancellationToken _) => email == TakenEmail);
        _users.Setup(x => x.CreateUserAsync(It.IsAny<UserModel>(), It.IsAny<CancellationToken>()))
            .Callback((UserModel user, CancellationToken _) => _created.Add(user))
            .Returns(Task.CompletedTask);
        _hasher.Setup(x => x.Hash(It.IsAny<string>())).Returns("bcrypt-hash");

        _host = new HostBuilder().ConfigureWebHost(web => web.UseTestServer().UseEnvironment("Testing")
            .ConfigureServices(services =>
            {
                services.AddCyberControllers();
                services.AddControllers().AddApplicationPart(typeof(AuthController).Assembly);
                services.AddSingleton<IOptions<CyberCorsOptions>>(
                    Options.Create(new CyberCorsOptions { Origins = ["http://localhost"] }));
                services.AddCyberDefaultCors();
                services.AddHealthChecks();
                services.AddSignalR();
                services.AddSingleton<IOptions<JwtOptions>>(Options.Create(new JwtOptions
                {
                    Issuer = "register-tests", Audience = "register-tests", SigningKey = new string('r', 64),
                }));
                services.AddCyberJwtAuthentication();
                services.AddCyberRateLimiting();
                services.AddSingleton<IMapper>(new MapperConfiguration(c => c.AddProfile<AuthMapper>()).CreateMapper());
                services.AddSingleton(_users.Object);
                services.AddSingleton(_hasher.Object);
                services.AddSingleton(Mock.Of<IJwtService>());
                services.AddSingleton(Mock.Of<IAuthTokenDefaultsService>());
                services.AddScoped<IRegisterUseCaseManager, RegisterUseCaseManager>();
                services.AddSingleton(_confirmation.Object);
                services.AddSingleton(Mock.Of<ILoginUseCaseManager>());
                services.AddSingleton(Mock.Of<IRefreshSessionUseCaseManager>());
            })
            .Configure(app => new StartUp(
                    app.ApplicationServices.GetRequiredService<IWebHostEnvironment>(),
                    new ConfigurationBuilder().Build())
                .Configure(app)))
            .Start();
        _client = _host.GetTestClient();
    }

    [Fact]
    public async Task Role_from_request_is_ignored_and_user_is_student()
    {
        using var response = await _client.PostAsJsonAsync("/public/auth/register", new
        {
            email = "new@example.com", fullName = "Петров Пётр", password = "Strong-pass-1", role = 3,
        });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var user = Assert.Single(_created);
        Assert.Equal(UserRole.Student, user.Role);
        Assert.False(user.MustChangePassword);
    }

    [Fact]
    public async Task Taken_email_gets_the_same_answer_as_a_new_one_without_token()
    {
        using var fresh = await Register("fresh@example.com");
        using var taken = await Register(TakenEmail);

        Assert.Equal(HttpStatusCode.Accepted, fresh.StatusCode);
        Assert.Equal(fresh.StatusCode, taken.StatusCode);
        var freshBody = await fresh.Content.ReadAsStringAsync();
        Assert.Equal(freshBody, await taken.Content.ReadAsStringAsync());
        Assert.DoesNotContain("accessToken", freshBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("userId", freshBody, StringComparison.OrdinalIgnoreCase);
        Assert.Single(_created);
        // Письмо подтверждения уходит только на новый адрес (CB-20), ответ от этого не меняется
        _confirmation.Verify(x => x.TrySendAsync(_created[0].Id, It.IsAny<CancellationToken>()), Times.Once);
        _confirmation.VerifyNoOtherCalls();
        // Пароль хэшируется в обоих случаях, чтобы время ответа не выдавало занятый адрес
        _hasher.Verify(x => x.Hash(It.IsAny<string>()), Times.Exactly(2));
    }

    [Fact]
    public async Task Invalid_email_is_rejected()
    {
        using var response = await Register("not-an-email");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_created);
    }

    [Fact]
    public async Task Too_many_registrations_from_one_ip_get_429()
    {
        for (var i = 0; i < RegisterRateLimit.PermitLimit; i++)
        {
            using var allowed = await Register($"user{i}@example.com");
            Assert.Equal(HttpStatusCode.Accepted, allowed.StatusCode);
        }

        using var limited = await Register("one-more@example.com");

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        var body = JsonDocument.Parse(await limited.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("auth.rate_limited", body.GetProperty("code").GetString());
        Assert.Equal(RegisterRateLimit.PermitLimit, _created.Count);
    }

    private Task<HttpResponseMessage> Register(string email) =>
        _client.PostAsJsonAsync("/public/auth/register", new
        {
            email, fullName = "Петров Пётр", password = "Strong-pass-1",
        });

    public void Dispose()
    {
        _client.Dispose();
        _host.Dispose();
    }
}
