using System.Net.Http.Headers;
using System.Text.Json;
using Api.Controllers;
using Api.Extensions;
using Application.Abstractions.Services.Analytics;
using Application.Abstractions.Services.Analytics.Contracts;
using Application.Abstractions.Services.Auth.Contracts;
using Application.DTO.Auth;
using Infrastructure.Auth.Options;
using Infrastructure.Auth.Services;
using Infrastructure.Core.Controllers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Security.Host.Cors;
using Security.Host.Cors.Options;

namespace Api.Tests.Support;

/// <summary>
/// Настоящий HTTP-конвейер (StartUp.Configure, JWT, обработчик ошибок) с настоящим GroupAnalyticsService;
/// репозиторий аналитики передаёт тест (Moq или настоящий на PostgreSQL).
/// </summary>
internal sealed class AnalyticsTestHost : IDisposable
{
    internal static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    private static readonly JwtOptions JwtSettings = new()
    {
        Issuer = "analytics-tests",
        Audience = "analytics-tests",
        SigningKey = "analytics-tests-signing-key-at-least-32-bytes"
    };

    private readonly IHost _host;

    internal AnalyticsTestHost(IGroupAnalyticsRepository repository)
    {
        _host = new HostBuilder().ConfigureWebHost(web => web
            .UseTestServer()
            .UseEnvironment("Testing")
            .ConfigureServices(services =>
            {
                services.AddCyberControllers();
                services.AddControllers().AddApplicationPart(typeof(TeacherAnalyticsController).Assembly);
                services.AddCyberDefaultCors();
                services.AddSingleton<IOptions<CyberCorsOptions>>(
                    Options.Create(new CyberCorsOptions { Origins = ["http://localhost"] }));
                services.AddHealthChecks();
                services.AddSignalR();
                services.AddHttpContextAccessor();
                services.AddSingleton<IOptions<JwtOptions>>(Options.Create(JwtSettings));
                services.AddCyberJwtAuthentication();
                services.AddScoped<IJwtService, JwtService>();
                services.AddSingleton<TimeProvider>(new FixedTime(Now));
                services.AddSingleton(repository);
                services.AddScoped<IGroupAnalyticsService, GroupAnalyticsService>();
            })
            .Configure(app => new StartUp(
                    app.ApplicationServices.GetRequiredService<IWebHostEnvironment>(),
                    new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build())
                .Configure(app)))
            .Start();
        Client = _host.GetTestClient();
    }

    internal HttpClient Client { get; }

    internal Task<HttpResponseMessage> Get(string url, Guid? userId, string? role)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (userId.HasValue && role is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(userId.Value, role));
        }

        return Client.SendAsync(request);
    }

    internal static async Task<JsonElement> Json(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    private static string Token(Guid userId, string role)
    {
        var jwt = new JwtService(Options.Create(JwtSettings), new HttpContextAccessor());

        return jwt.GenerateAccessToken(new TokenUserDataDto(userId, "tests", Guid.NewGuid(), [], [role])).AccessToken;
    }

    public void Dispose()
    {
        Client.Dispose();
        _host.Dispose();
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
