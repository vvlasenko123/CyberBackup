using System.Net;
using System.Text;
using Api.Controllers;
using Api.Extensions;
using Api.Mappings;
using Application.Abstractions.Services.Auth;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.UseCases.Auth.Contracts;
using Application.Abstractions.UseCases.Auth.Register;
using AutoMapper;
using Domain.Repositories;
using Infrastructure.Auth.Options;
using Infrastructure.Core.Controllers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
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
/// Адрес клиента за прокси (EXTRA-SEC): X-Forwarded-For принимается только от доверенного прокси,
/// иначе лимиты по IP либо общие на всех (все за прокси), либо обходятся подделкой заголовка
/// </summary>
public sealed class ForwardedHeadersTests
{
    private static readonly IPAddress DockerProxy = IPAddress.Parse("172.18.0.5");
    private static readonly IPAddress Outsider = IPAddress.Parse("198.51.100.7");

    [Fact]
    public async Task Clients_behind_a_trusted_proxy_get_separate_register_limits()
    {
        using var host = StartHost();

        for (var i = 0; i < RegisterRateLimit.PermitLimit; i++)
        {
            Assert.Equal(HttpStatusCode.Accepted, await Register(host, DockerProxy, "203.0.113.10"));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await Register(host, DockerProxy, "203.0.113.10"));
        // Другой клиент за тем же прокси не наказан за соседа
        Assert.Equal(HttpStatusCode.Accepted, await Register(host, DockerProxy, "203.0.113.11"));
    }

    [Fact]
    public async Task Untrusted_sender_cannot_escape_the_limit_by_spoofing_the_header()
    {
        using var host = StartHost();

        for (var i = 0; i < RegisterRateLimit.PermitLimit; i++)
        {
            Assert.Equal(HttpStatusCode.Accepted, await Register(host, Outsider, $"203.0.113.{i + 1}"));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await Register(host, Outsider, "203.0.113.200"));
    }

    [Fact]
    public async Task Only_the_hop_appended_by_the_trusted_proxy_is_used()
    {
        using var host = StartHost();

        // Клиент сам прислал «1.1.1.1», nginx дописал настоящий адрес; лимит считается по настоящему
        for (var i = 0; i < RegisterRateLimit.PermitLimit; i++)
        {
            Assert.Equal(HttpStatusCode.Accepted, await Register(host, DockerProxy, $"10.9.9.{i}, 203.0.113.50"));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await Register(host, DockerProxy, "10.9.9.200, 203.0.113.50"));
    }

    [Fact]
    public async Task Explicit_proxy_list_replaces_the_default_networks()
    {
        using var host = StartHost(new Dictionary<string, string?>
        {
            ["TrustedProxyOptions:KnownProxies:0"] = "10.0.0.5"
        });

        // Сеть Docker больше не доверенная: заголовок от неё игнорируется
        for (var i = 0; i < RegisterRateLimit.PermitLimit; i++)
        {
            Assert.Equal(HttpStatusCode.Accepted, await Register(host, DockerProxy, $"203.0.113.{i + 1}"));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await Register(host, DockerProxy, "203.0.113.99"));
        Assert.Equal(HttpStatusCode.Accepted, await Register(host, IPAddress.Parse("10.0.0.5"), "203.0.113.99"));
    }

    [Theory]
    [InlineData("0.0.0.0/0")]
    [InlineData("::/0")]
    [InlineData("not-a-network")]
    public void Trusting_everyone_or_garbage_fails_validation(string network)
    {
        var options = new TrustedProxyOptions { KnownNetworks = [network] };

        Assert.True(options.Validate(null, options).Failed);
    }

    [Fact]
    public void Defaults_trust_loopback_and_docker_only_and_never_the_host_header()
    {
        var options = new TrustedProxyOptions();
        var forwarded = new ForwardedHeadersOptions();

        CyberForwardedHeadersExtensions.Apply(forwarded, options);

        Assert.False(options.Validate(null, options).Failed);
        Assert.Equal(ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto, forwarded.ForwardedHeaders);
        Assert.Empty(forwarded.KnownProxies);
        Assert.Equal(["127.0.0.0/8", "::1/128", "172.16.0.0/12"],
            forwarded.KnownIPNetworks.Select(x => x.ToString()).ToArray());
    }

    [Fact]
    public void Blank_values_from_compose_mean_defaults()
    {
        var options = new TrustedProxyOptions { KnownNetworks = [""], KnownProxies = [" "] };

        Assert.False(options.Validate(null, options).Failed);
        Assert.Equal(TrustedProxyOptions.DefaultNetworks, options.EffectiveNetworks);
    }

    [Fact]
    public void Disabled_proxy_support_ignores_forwarded_headers()
    {
        var forwarded = new ForwardedHeadersOptions();

        CyberForwardedHeadersExtensions.Apply(forwarded, new TrustedProxyOptions { Enabled = false });

        Assert.Equal(ForwardedHeaders.None, forwarded.ForwardedHeaders);
        Assert.Empty(forwarded.KnownIPNetworks);
    }

    private static async Task<HttpStatusCode> Register(IHost host, IPAddress remote, string forwardedFor)
    {
        var email = $"u{Guid.NewGuid():N}@example.com";
        var context = await host.GetTestServer().SendAsync(c =>
        {
            c.Connection.RemoteIpAddress = remote;
            c.Request.Method = HttpMethods.Post;
            c.Request.Path = "/public/auth/register";
            c.Request.Headers["X-Forwarded-For"] = forwardedFor;
            c.Request.ContentType = "application/json";
            c.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(
                $$"""{"email":"{{email}}","fullName":"Петров Пётр","password":"Strong-pass-1"}"""));
        });

        return (HttpStatusCode)context.Response.StatusCode;
    }

    private static IHost StartHost(Dictionary<string, string?>? settings = null)
    {
        var users = new Mock<IUserRepository>();
        var hasher = new Mock<IPasswordHashService>();
        hasher.Setup(x => x.Hash(It.IsAny<string>())).Returns("bcrypt-hash");

        return new HostBuilder()
            .ConfigureAppConfiguration(c => c.AddInMemoryCollection(settings ?? []))
            .ConfigureWebHost(web => web.UseTestServer().UseEnvironment("Testing")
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
                        Issuer = "proxy-tests", Audience = "proxy-tests", SigningKey = new string('p', 64),
                    }));
                    services.AddCyberJwtAuthentication();
                    services.AddCyberForwardedHeaders();
                    services.AddCyberRateLimiting();
                    services.AddSingleton<IMapper>(new MapperConfiguration(c => c.AddProfile<AuthMapper>()).CreateMapper());
                    services.AddSingleton(users.Object);
                    services.AddSingleton(hasher.Object);
                    services.AddSingleton(Mock.Of<IJwtService>());
                    services.AddSingleton(Mock.Of<IAuthTokenDefaultsService>());
                    services.AddScoped<IRegisterUseCaseManager, RegisterUseCaseManager>();
                    services.AddSingleton(Mock.Of<IEmailConfirmationService>());
                    services.AddSingleton(Mock.Of<ILoginUseCaseManager>());
                    services.AddSingleton(Mock.Of<IRefreshSessionUseCaseManager>());
                })
                .Configure(app => new StartUp(
                        app.ApplicationServices.GetRequiredService<IWebHostEnvironment>(),
                        new ConfigurationBuilder().Build())
                    .Configure(app)))
            .Start();
    }
}
