using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Api.Auth;
using Api.Controllers;
using Api.Extensions;
using Api.Mappings;
using Application.Abstractions.Services.Auth;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.UseCases.Auth.PasswordRecovery;
using Tests.Support;
using Application.Abstractions.Services.Calendar;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Groups.Contracts;
using Application.Abstractions.UseCases.Auth;
using Application.Abstractions.UseCases.Auth.Contracts;
using Application.Abstractions.UseCases.User;
using Application.Abstractions.UseCases.User.Contracts;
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
    /// <summary>Все выданные refresh-токены по хэшу (отозванные тоже остаются, как строки в БД).</summary>
    internal ConcurrentDictionary<string, RefreshTokenModel> Sessions { get; } = new();
    internal ConcurrentDictionary<string, DateTimeOffset> Revoked { get; } = new();
    internal ConcurrentDictionary<string, Guid> Rotated { get; } = new();
    /// <summary>Токены из писем, очередь и счётчики CB-20; пользователь хоста зарегистрирован в нём</summary>
    internal InMemoryAccountStore Accounts { get; } = new();
    internal TestClock Clock { get; } = new();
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
        Accounts.AddUser(User.Email.Value, User.Id);
        // Смена пароля по ссылке меняет пароль пользователя, которым входит LoginUseCaseManager
        Accounts.PasswordChanged = (id, hash) => {
            if (id != User.Id) return;
            var u = User;
            User = new UserModel(u.Id, u.Email, u.FullName, new PasswordHash(hash), u.Role, u.IsActive, false,
                u.CreatedBy, u.CreatedAt, u.UpdatedAt, u.AvatarPath, u.AvatarUpdatedAt, u.Phone, u.Telegram, u.Vk);
        };
        Users.Setup(x => x.GetByEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string email, CancellationToken _) => email == User.Email.Value ? User : null);
        Users.Setup(x => x.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => id == User.Id ? User : null);
        Tokens.Setup(x => x.CreateRefreshTokenAsync(It.IsAny<RefreshTokenModel>(), It.IsAny<CancellationToken>()))
            .Callback((RefreshTokenModel token, CancellationToken _) => Sessions[token.TokenHash] = token)
            .Returns(Task.CompletedTask);
        // Семантика SQL из RefreshTokenRepository; lock заменяет блокировку строки в PostgreSQL.
        Tokens.Setup(x => x.RotateAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<string>(),
                It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string hash, Guid newId, string newHash, DateTimeOffset now, DateTimeOffset expires,
                CancellationToken _) => {
                lock (Sessions) {
                    if (!Sessions.TryGetValue(hash, out var token) || !token.IsActive(now) || Revoked.ContainsKey(hash)
                        || (token.UserId == User.Id && !User.IsActive)) return null;
                    Revoked[hash] = now;
                    Rotated[hash] = newId;
                    Sessions[newHash] = new RefreshTokenModel(newId, token.UserId, newHash, token.SessionId, now, expires);
                    return new RefreshSession(token.UserId, token.SessionId);
                }
            });
        Tokens.Setup(x => x.FindAsync(It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string hash, DateTimeOffset now, CancellationToken _) => {
                lock (Sessions) {
                    return Sessions.TryGetValue(hash, out var token)
                        ? new RefreshTokenState(token.UserId, token.SessionId, Revoked.ContainsKey(hash),
                            Rotated.ContainsKey(hash), token.ExpiresAtUtc <= now, token.UserId == User.Id && User.IsActive)
                        : null;
                }
            });
        Tokens.Setup(x => x.RevokeSessionAsync(It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback((string hash, DateTimeOffset now, CancellationToken _) => {
                lock (Sessions) {
                    if (!Sessions.TryGetValue(hash, out var presented)) return;
                    foreach (var (key, _) in Sessions.Where(x => x.Value.SessionId == presented.SessionId))
                        Revoked.TryAdd(key, now);
                }
            })
            .Returns(Task.CompletedTask);
        Tokens.Setup(x => x.RevokeAllForUserAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<Guid?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid userId, DateTimeOffset now, Guid? except, CancellationToken _) => {
                lock (Sessions) {
                    return Sessions.Count(x => x.Value.UserId == userId && x.Value.SessionId != except
                        && Revoked.TryAdd(x.Key, now));
                }
            });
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
                services.AddSingleton<IMapper>(new MapperConfiguration(c => { c.AddProfile<AuthMapper>(); c.AddProfile<UserMapper>(); }).CreateMapper());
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
                services.AddScoped<IChangePasswordUseCaseManager, ChangePasswordUseCaseManager>();
                services.AddSingleton<IUserActionTokenRepository>(Accounts);
                services.AddSingleton<IEmailOutboxRepository>(Accounts);
                services.AddSingleton<IRateLimitCounterRepository>(Accounts);
                services.AddSingleton<TimeProvider>(Clock);
                services.AddSingleton(Options.Create(new AccountEmailOptions { PublicAppUrl = "https://neolab.test" }));
                services.AddScoped<IRequestRateLimiter, RequestRateLimiter>();
                services.AddScoped<IEmailConfirmationService, EmailConfirmationService>();
                services.AddScoped<IPasswordRecoveryUseCaseManager, PasswordRecoveryUseCaseManager>();
                services.AddScoped<IEmailConfirmationUseCaseManager, EmailConfirmationUseCaseManager>();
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
