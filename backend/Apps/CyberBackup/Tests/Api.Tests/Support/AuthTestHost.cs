using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Api.Auth;
using Api.Controllers;
using Api.Extensions;
using Api.Mappings;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Groups.Contracts;
using Application.Abstractions.UseCases.Auth;
using Application.Abstractions.UseCases.Auth.Contracts;
using Application.DTO.Auth;
using Application.Abstractions.Services.Mail;
using Application.DTO.Groups;
using Application.Features.Auth.Login;
using AutoMapper;
using Domain.Auth;
using Domain.Repositories;
using Domain.User;
using Domain.User.Enums;
using Domain.User.ValueObjects;
using Infrastructure.Auth.Options;
using Infrastructure.Auth.Services;
using Infrastructure.Core.Controllers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Moq;
using Security.Host.Cors;
using Security.Host.Cors.Options;

namespace Api.Tests.Support;

// Real HTTP pipeline, JWT, password hashing and auth use cases; persistence is isolated per test.
internal sealed class AuthTestHost : IDisposable
{
    internal static readonly JwtOptions JwtSettings = new() {
        Issuer = "auth-tests", Audience = "auth-tests", SigningKey = new string('t', 64),
    };
    internal const string Password = "Test-password-123";
    internal UserModel User { get; set; }
    internal Mock<IEmailSender> Mail { get; } = new();
    internal Mock<IUserRepository> Users { get; } = new();
    internal Mock<IRefreshTokenRepository> Tokens { get; } = new();
    internal Mock<INotificationRepository> Notifications { get; } = new();
    internal ConcurrentDictionary<string, RefreshTokenModel> Sessions { get; } = new();
    internal IHost Host { get; }
    internal HttpClient Client { get; }

    internal AuthTestHost(Action<IServiceCollection>? configureServices = null)
    {
        var passwordHash = new BcryptPasswordHashService(Options.Create(new PasswordHashOptions {
            Pepper = Convert.ToBase64String(new byte[32]), WorkFactor = 10,
        }));
        User = new UserModel(Guid.NewGuid(), new Email("user@example.com"), new FullName("Test User"),
            new PasswordHash(passwordHash.Hash(Password)), UserRole.Student, true, false, null,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, null, null, null, null);
        Users.Setup(x => x.GetByEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string email, CancellationToken _) => email == User.Email.Value ? User : null);
        Users.Setup(x => x.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => id == User.Id ? User : null);
        Tokens.Setup(x => x.CreateRefreshTokenAsync(It.IsAny<RefreshTokenModel>(), It.IsAny<CancellationToken>()))
            .Callback((RefreshTokenModel token, CancellationToken _) => Sessions[token.TokenHash] = token)
            .Returns(Task.CompletedTask);
        Tokens.Setup(x => x.ExtendAsync(It.IsAny<string>(), It.IsAny<DateTimeOffset>(),
                It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string hash, DateTimeOffset now, DateTimeOffset _, CancellationToken _) =>
                Sessions.TryGetValue(hash, out var token) && token.IsActive(now)
                    ? new RefreshSession(token.UserId, token.SessionId) : null);
        Tokens.Setup(x => x.RevokeAsync(It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback((string hash, DateTimeOffset _, CancellationToken _) => Sessions.TryRemove(hash, out _))
            .Returns(Task.CompletedTask);
        Notifications.Setup(x => x.GetForUserAsync(It.IsAny<Guid>(), 50, It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        var groups = new Mock<IGroupService>();
        groups.Setup(x => x.GetGroupsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<GetGroupListItemDto>());
        var limiter = new Mock<IPasswordAttemptLimiter>();
        limiter.Setup(x => x.BeginAttemptAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PasswordAttemptResult(true, 4, null, 0));
        var refresh = new RefreshTokenService(Options.Create(new RefreshTokenOptions()));
        Host = new HostBuilder().ConfigureWebHost(web => web.UseTestServer().UseEnvironment("Testing")
            .ConfigureServices(services => {
                services.AddCyberControllers();
                services.AddControllers().AddApplicationPart(typeof(AuthController).Assembly);
                services.AddSingleton<IMapper>(new MapperConfiguration(c => c.AddProfile<AuthMapper>()).CreateMapper());
                services.AddSingleton<IOptions<CyberCorsOptions>>(Options.Create(new CyberCorsOptions { Origins = ["http://localhost"] }));
                services.AddCyberDefaultCors();
                services.AddHealthChecks();
                services.AddSignalR();
                services.AddSingleton<IUserIdProvider, JwtSubUserIdProvider>();
                services.AddScoped<INotificationPushService, SignalRNotificationPushService>();
                services.AddHttpContextAccessor();
                services.AddSingleton<IOptions<JwtOptions>>(Options.Create(JwtSettings));
                services.AddCyberJwtAuthentication();
                services.AddScoped<IJwtService, JwtService>();
                services.AddScoped<AppendLoginCookiesFilter>();
                services.AddSingleton(Mail.Object);
                services.AddSingleton(Users.Object);
                services.AddSingleton(Tokens.Object);
                services.AddSingleton(Notifications.Object);
                services.AddSingleton(groups.Object);
                services.AddSingleton(limiter.Object);
                services.AddSingleton<IPasswordHashService>(passwordHash);
                services.AddSingleton<IRefreshTokenService>(refresh);
                services.AddSingleton<IAuthTokenDefaultsService>(new AuthTokenDefaultsService(Options.Create(
                    new AuthTokenOptions { ClientId = "web", Scopes = ["api"] })));
                services.AddSingleton(Mock.Of<IRegisterUseCaseManager>());
                services.AddScoped<ILoginUseCaseManager, LoginUseCaseManager>();
                services.AddScoped<IRefreshSessionUseCaseManager, RefreshSessionUseCaseManager>();
                configureServices?.Invoke(services);
            })
            .Configure(app => new StartUp(app.ApplicationServices.GetRequiredService<IWebHostEnvironment>(),
                new ConfigurationBuilder().Build()).Configure(app))).Start();
        Client = Host.GetTestClient();
    }

    internal string Token(string role = "student", string kind = "valid", Guid? userId = null)
    {
        var now = DateTime.UtcNow;
        var key = kind == "signature" ? new string('x', 64) : JwtSettings.SigningKey;
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: kind == "issuer" ? "wrong" : JwtSettings.Issuer,
            audience: kind == "audience" ? "wrong" : JwtSettings.Audience,
            claims: [new Claim("sub", (userId ?? User.Id).ToString()), new Claim("role", role)],
            notBefore: kind == "future" ? now.AddHours(1) : now.AddHours(-2),
            expires: kind == "expired" ? now.AddHours(-1) : now.AddHours(2),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256)));
    }

    public void Dispose() { Client.Dispose(); Host.Dispose(); }
}
