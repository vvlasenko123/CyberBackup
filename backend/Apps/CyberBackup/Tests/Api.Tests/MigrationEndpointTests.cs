using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Api;
using Api.Controllers;
using Api.Extensions;
using Infrastructure.Auth.Options;
using Infrastructure.Core;
using Infrastructure.Core.Controllers;
using Infrastructure.Database.Migrations.Contracts;
using Infrastructure.Database.Migrations.Controller;
using Infrastructure.Database.Options;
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
/// Служебные маршруты /internal/migrations: только суперадмин и только при явно включённой опции.
/// </summary>
public sealed class MigrationEndpointTests
{
    private static readonly JwtOptions JwtSettings = new()
    {
        Issuer = "migration-tests", Audience = "migration-tests", SigningKey = new string('m', 64),
    };

    public static TheoryData<string, string> Routes => new()
    {
        { "GET", "/internal/migrations/get-all" },
        { "GET", "/internal/migrations/latest" },
        { "POST", "/internal/migrations/apply" },
        { "POST", "/internal/migrations/rollback" },
    };

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Anonymous_request_is_rejected_even_when_enabled(string method, string path)
    {
        using var host = new Host(enabled: true);
        using var response = await host.Send(method, path, role: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        host.Repository.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("student")]
    [InlineData("teacher")]
    [InlineData("admin")]
    public async Task Non_superadmin_is_forbidden_even_when_enabled(string role)
    {
        using var host = new Host(enabled: true);
        using var response = await host.Send("POST", "/internal/migrations/rollback", role);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        host.Repository.VerifyNoOtherCalls();
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Superadmin_gets_404_while_option_is_off_by_default(string method, string path)
    {
        using var host = new Host(enabled: null);
        using var response = await host.Send(method, path, "superadmin");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        host.Repository.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Superadmin_gets_404_in_production_even_when_enabled()
    {
        using var host = new Host(enabled: true, environment: Environments.Production);
        using var response = await host.Send("POST", "/internal/migrations/rollback", "superadmin");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        host.Repository.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Superadmin_can_rollback_when_option_is_enabled_outside_production()
    {
        using var host = new Host(enabled: true);
        using var response = await host.Send("POST", "/internal/migrations/rollback", "superadmin");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        host.Repository.Verify(x => x.MigrateDownAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Маршрутизация ASP.NET Core не различает регистр, а защита висит на действии (атрибут и фильтры),
    /// а не на сравнении строки пути. Поэтому вариации пути попадают в то же действие и под те же проверки.
    /// </summary>
    public static TheoryData<string> RollbackPathVariants => new()
    {
        "/INTERNAL/MIGRATIONS/ROLLBACK",
        "/Internal/Migrations/Rollback",
        "/internal/MIGRATIONS/rollback",
        "/internal/migrations/rollback/",
        "/internal/migrations/%72ollback",
    };

    [Theory]
    [MemberData(nameof(RollbackPathVariants))]
    public async Task Path_case_and_encoding_variants_reach_the_same_protected_action(string path)
    {
        using (var anonymous = new Host(enabled: true))
        using (var response = await anonymous.Send("POST", path, role: null))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            anonymous.Repository.VerifyNoOtherCalls();
        }

        using (var student = new Host(enabled: true))
        using (var response = await student.Send("POST", path, "student"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            student.Repository.VerifyNoOtherCalls();
        }

        using (var optionOff = new Host(enabled: null))
        using (var response = await optionOff.Send("POST", path, "superadmin"))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            optionOff.Repository.VerifyNoOtherCalls();
        }

        using (var production = new Host(enabled: true, environment: Environments.Production))
        using (var response = await production.Send("POST", path, "superadmin"))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            production.Repository.VerifyNoOtherCalls();
        }

        // Контроль: тот же путь действительно ведёт в действие отката, а не «не найден» случайно
        using (var allowed = new Host(enabled: true))
        using (var response = await allowed.Send("POST", path, "superadmin"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            allowed.Repository.Verify(x => x.MigrateDownAsync(It.IsAny<CancellationToken>()), Times.Once);
        }
    }

    private sealed class Host : IDisposable
    {
        private readonly IHost _host;
        private readonly HttpClient _client;

        internal Mock<IMigrationRepository> Repository { get; } = new();

        internal Host(bool? enabled, string environment = "Staging")
        {
            var postgres = enabled is null
                ? new PostgresOptions { ConnectionString = "Host=unused" }
                : new PostgresOptions { ConnectionString = "Host=unused", MigrationEndpointsEnabled = enabled.Value };

            _host = new HostBuilder().ConfigureWebHost(web => web.UseTestServer().UseEnvironment(environment)
                .ConfigureServices(services =>
                {
                    services.AddCyberControllers();
                    services.AddControllers()
                        .AddApplicationPart(typeof(AuthController).Assembly)
                        .AddApplicationPart(typeof(MigrationController).Assembly);
                    services.AddSingleton<IOptions<CyberCorsOptions>>(
                        Options.Create(new CyberCorsOptions { Origins = ["http://localhost"] }));
                    services.AddCyberDefaultCors();
                    services.AddHealthChecks();
                    services.AddSignalR();
                    services.AddSingleton<IOptions<JwtOptions>>(Options.Create(JwtSettings));
                    services.AddCyberJwtAuthentication();
                    services.AddCore();
                    services.AddSingleton<IOptions<PostgresOptions>>(Options.Create(postgres));
                    services.AddSingleton(Repository.Object);
                })
                .Configure(app => new StartUp(
                        app.ApplicationServices.GetRequiredService<IWebHostEnvironment>(),
                        new ConfigurationBuilder().Build())
                    .Configure(app)))
                .Start();
            _client = _host.GetTestClient();
        }

        internal Task<HttpResponseMessage> Send(string method, string path, string? role)
        {
            var request = new HttpRequestMessage(new HttpMethod(method), path);
            if (role is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(role));
            }

            return _client.SendAsync(request);
        }

        private static string Token(string role)
        {
            var now = DateTime.UtcNow;
            return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
                issuer: JwtSettings.Issuer,
                audience: JwtSettings.Audience,
                claims: [new Claim("sub", Guid.NewGuid().ToString()), new Claim("role", role)],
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
}
