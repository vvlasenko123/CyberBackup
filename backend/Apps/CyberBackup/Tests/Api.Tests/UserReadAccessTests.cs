using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Api;
using Api.Controllers;
using Api.Extensions;
using Api.Mappings;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Groups.Contracts;
using Application.Abstractions.Services.User.Contracts;
using Application.Abstractions.UseCases.User;
using Application.Abstractions.UseCases.User.Contracts;
using AutoMapper;
using Domain.User;
using Domain.User.Enums;
using Domain.User.ValueObjects;
using Infrastructure.Auth.Options;
using Infrastructure.Auth.Services;
using Infrastructure.Core.Controllers;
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
/// GET /public/api/v1/user/get/{id}: карточку с почтой и контактами видит только сам пользователь,
/// администратор или суперадмин; чужая карточка для остальных — 404, как будто её нет.
/// </summary>
public sealed class UserReadAccessTests : IDisposable
{
    private static readonly JwtOptions JwtSettings = new()
    {
        Issuer = "user-read-tests", Audience = "user-read-tests", SigningKey = new string('u', 64),
    };

    private static readonly UserModel Target = NewUser("target@example.com", UserRole.Student);

    private readonly Mock<IGetUserService> _users = new();
    private readonly IHost _host;
    private readonly HttpClient _client;

    public UserReadAccessTests()
    {
        _users.Setup(x => x.Get(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => id == Target.Id ? Target : null);

        _host = new HostBuilder().ConfigureWebHost(web => web.UseTestServer().UseEnvironment("Testing")
            .ConfigureServices(services =>
            {
                services.AddCyberControllers();
                services.AddControllers().AddApplicationPart(typeof(UserController).Assembly);
                services.AddSingleton<IOptions<CyberCorsOptions>>(
                    Options.Create(new CyberCorsOptions { Origins = ["http://localhost"] }));
                services.AddCyberDefaultCors();
                services.AddHealthChecks();
                services.AddSignalR();
                services.AddHttpContextAccessor();
                services.AddSingleton<IOptions<JwtOptions>>(Options.Create(JwtSettings));
                services.AddCyberJwtAuthentication();
                services.AddScoped<IJwtService, JwtService>();
                services.AddSingleton<IMapper>(
                    new MapperConfiguration(c => c.AddProfile<UserMapper>()).CreateMapper());
                services.AddSingleton(_users.Object);
                services.AddScoped<IGetUserUseCaseManager, GetUserUseCaseManager>();
                services.AddSingleton(Mock.Of<ICreateUserUseCaseManager>());
                services.AddSingleton(Mock.Of<IUpdateUserUseCaseManager>());
                services.AddSingleton(Mock.Of<IDeleteUserUseCaseManager>());
                services.AddSingleton(Mock.Of<IGroupService>());
            })
            .Configure(app => new StartUp(
                    app.ApplicationServices.GetRequiredService<IWebHostEnvironment>(),
                    new ConfigurationBuilder().Build())
                .Configure(app)))
            .Start();
        _client = _host.GetTestClient();
    }

    [Fact]
    public async Task Anonymous_request_is_rejected()
    {
        using var response = await Get(Target.Id, role: null, caller: Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        _users.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task User_can_read_own_card()
    {
        using var response = await Get(Target.Id, "student", caller: Target.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Target.Email.Value, (await Json(response)).GetProperty("email").GetString());
    }

    [Theory]
    [InlineData("student")]
    [InlineData("teacher")]
    public async Task Other_users_card_is_hidden_as_not_found(string role)
    {
        using var response = await Get(Target.Id, role, caller: Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("user.not_found", body);
        Assert.DoesNotContain(Target.Email.Value, body);
        _users.Verify(x => x.Get(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("superadmin")]
    public async Task Admins_can_read_any_card(string role)
    {
        using var response = await Get(Target.Id, role, caller: Guid.NewGuid());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Target.Email.Value, (await Json(response)).GetProperty("email").GetString());
    }

    [Fact]
    public async Task Missing_user_is_not_found_for_admin()
    {
        using var response = await Get(Guid.NewGuid(), "admin", caller: Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private Task<HttpResponseMessage> Get(Guid id, string? role, Guid caller)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"/public/api/v1/user/get/{id}");
        if (role is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(role, caller));
        }

        return _client.SendAsync(request);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    private static string Token(string role, Guid userId)
    {
        var now = DateTime.UtcNow;
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: JwtSettings.Issuer,
            audience: JwtSettings.Audience,
            claims: [new Claim("sub", userId.ToString()), new Claim("role", role)],
            notBefore: now.AddMinutes(-1),
            expires: now.AddMinutes(10),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtSettings.SigningKey)),
                SecurityAlgorithms.HmacSha256)));
    }

    private static UserModel NewUser(string email, UserRole role) => new(
        Guid.NewGuid(), new Email(email), new FullName("Иванов Иван"), new PasswordHash("hash"), role,
        true, false, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, null, null, "ivanov", null);

    public void Dispose()
    {
        _client.Dispose();
        _host.Dispose();
    }
}
