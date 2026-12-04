using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Api;
using Api.Controllers;
using Api.Extensions;
using Api.Services.Laboratories;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.DTO.Laboratories;
using Infrastructure.Auth.Options;
using Infrastructure.Core.Controllers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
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
/// Загрузка отчёта на настоящем Kestrel с глобальным лимитом тела 1 МБ, как в KestrelOptionsExtension:
/// сервис принимает отчёт до 10 МБ, значит маршрут должен пропускать такое тело и отсекать заметно большее.
/// </summary>
public sealed class ReportUploadSizeLimitTests : IAsyncLifetime
{
    private static readonly JwtOptions JwtSettings = new()
    {
        Issuer = "report-size-tests", Audience = "report-size-tests", SigningKey = new string('s', 64),
    };

    private readonly Mock<ILaboratoryService> _laboratories = new();
    private IHost _host = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _laboratories.Setup(x => x.UploadReportAsync(
                It.IsAny<Guid>(), It.IsAny<UploadLaboratoryReportFileDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, UploadLaboratoryReportFileDto file, CancellationToken _) =>
                new UploadLaboratoryReportResponse { FileName = file.FileName, FileSizeBytes = file.Length });

        _host = new HostBuilder().ConfigureWebHost(web => web
                .UseKestrel(options =>
                {
                    options.Limits.MaxRequestBodySize = 1 * 1024 * 1024;
                    options.Listen(IPAddress.Loopback, 0);
                })
                .UseEnvironment("Testing")
                .ConfigureServices(services =>
                {
                    services.AddCyberControllers();
                    services.AddControllers().AddApplicationPart(typeof(LaboratoriesController).Assembly);
                    services.AddSingleton<IOptions<CyberCorsOptions>>(
                        Options.Create(new CyberCorsOptions { Origins = ["http://localhost"] }));
                    services.AddCyberDefaultCors();
                    services.AddHealthChecks();
                    services.AddSignalR();
                    services.AddSingleton<IOptions<JwtOptions>>(Options.Create(JwtSettings));
                    services.AddCyberJwtAuthentication();
                    services.AddSingleton(_laboratories.Object);
                    services.AddSingleton(Mock.Of<ILaboratoryReportFileStorage>());
                    services.AddScoped<ILaboratoryReportUploadRequestFactory, LaboratoryReportUploadRequestFactory>();
                })
                .Configure(app => new StartUp(
                        app.ApplicationServices.GetRequiredService<IWebHostEnvironment>(),
                        new ConfigurationBuilder().Build())
                    .Configure(app)))
            .Build();
        await _host.StartAsync();

        var address = _host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        _client = new HttpClient { BaseAddress = new Uri(address) };
    }

    [Fact]
    public async Task Report_of_five_megabytes_is_accepted()
    {
        using var response = await Upload(5 * 1024 * 1024);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        _laboratories.Verify(x => x.UploadReportAsync(
            It.IsAny<Guid>(), It.Is<UploadLaboratoryReportFileDto>(f => f.Length == 5 * 1024 * 1024),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Body_far_above_the_report_limit_is_rejected_before_the_service()
    {
        using var response = await Upload(12 * 1024 * 1024);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        _laboratories.VerifyNoOtherCalls();
    }

    private async Task<HttpResponseMessage> Upload(int bytes)
    {
        var content = new byte[bytes];
        "%PDF-1.4\n"u8.CopyTo(content);
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        var request = new HttpRequestMessage(HttpMethod.Post, $"/public/api/v1/laboratories/{Guid.NewGuid()}/reports")
        {
            Content = new MultipartFormDataContent { { file, "File", "report.pdf" } },
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token());
        try
        {
            return await _client.SendAsync(request);
        }
        catch (HttpRequestException)
        {
            // Kestrel может закрыть соединение раньше, чем клиент дошлёт тело
            return new HttpResponseMessage(HttpStatusCode.RequestEntityTooLarge);
        }
    }

    private static string Token()
    {
        var now = DateTime.UtcNow;
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: JwtSettings.Issuer,
            audience: JwtSettings.Audience,
            claims: [new Claim("sub", Guid.NewGuid().ToString()), new Claim("role", "student")],
            notBefore: now.AddMinutes(-1),
            expires: now.AddMinutes(10),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtSettings.SigningKey)),
                SecurityAlgorithms.HmacSha256)));
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _host.StopAsync();
        _host.Dispose();
    }
}
