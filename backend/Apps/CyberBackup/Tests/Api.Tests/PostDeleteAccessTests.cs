using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Api;
using Api.Controllers;
using Api.Extensions;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Posts;
using Application.Abstractions.Services.Posts.Contracts;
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
/// DELETE /public/api/v1/posts/{id}: удаляет автор или администратор/суперадмин.
/// Репозиторий-заглушка повторяет условие SQL: пост удаляется, только если он свой или передан isAdmin.
/// </summary>
public sealed class PostDeleteAccessTests : IDisposable
{
    private static readonly JwtOptions JwtSettings = new()
    {
        Issuer = "post-tests", Audience = "post-tests", SigningKey = new string('p', 64),
    };

    private static readonly Guid AuthorId = Guid.NewGuid();
    private static readonly Guid PostId = Guid.NewGuid();

    private readonly Mock<IPostRepository> _posts = new();
    private readonly IHost _host;
    private readonly HttpClient _client;

    public PostDeleteAccessTests()
    {
        _posts.Setup(x => x.DeletePostAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid postId, Guid userId, bool isAdmin, CancellationToken _) =>
                postId == PostId && (isAdmin || userId == AuthorId));

        _host = new HostBuilder().ConfigureWebHost(web => web.UseTestServer().UseEnvironment("Testing")
            .ConfigureServices(services =>
            {
                services.AddCyberControllers();
                services.AddControllers().AddApplicationPart(typeof(PostsController).Assembly);
                services.AddSingleton<IOptions<CyberCorsOptions>>(
                    Options.Create(new CyberCorsOptions { Origins = ["http://localhost"] }));
                services.AddCyberDefaultCors();
                services.AddHealthChecks();
                services.AddSignalR();
                services.AddHttpContextAccessor();
                services.AddSingleton<IOptions<JwtOptions>>(Options.Create(JwtSettings));
                services.AddCyberJwtAuthentication();
                services.AddScoped<IJwtService, JwtService>();
                services.AddSingleton(_posts.Object);
                services.AddScoped<IPostService, PostService>();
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
        using var response = await Delete(PostId, role: null, caller: AuthorId);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        _posts.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Student_is_forbidden()
    {
        using var response = await Delete(PostId, "student", caller: AuthorId);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        _posts.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Author_teacher_deletes_own_post()
    {
        using var response = await Delete(PostId, "teacher", caller: AuthorId);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        _posts.Verify(x => x.DeletePostAsync(PostId, AuthorId, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Other_teacher_cannot_delete_foreign_post()
    {
        var otherTeacher = Guid.NewGuid();
        using var response = await Delete(PostId, "teacher", caller: otherTeacher);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("post.not_found", await response.Content.ReadAsStringAsync());
        _posts.Verify(x => x.DeletePostAsync(PostId, otherTeacher, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("superadmin")]
    public async Task Admins_delete_any_post(string role)
    {
        using var response = await Delete(PostId, role, caller: Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        _posts.Verify(x => x.DeletePostAsync(PostId, It.IsAny<Guid>(), true, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Missing_post_is_not_found()
    {
        using var response = await Delete(Guid.NewGuid(), "admin", caller: Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("student", true, false)]
    [InlineData("teacher", false, false)]
    [InlineData("admin", false, true)]
    [InlineData("superadmin", false, true)]
    public async Task Feed_passes_role_scope_and_delete_right_to_repository(string role, bool studentScope, bool isAdmin)
    {
        var caller = Guid.NewGuid();
        _posts.Setup(x => x.GetPostsAsync(It.IsAny<Application.DTO.Posts.GetPostsRequest>(), caller, studentScope, isAdmin,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Application.DTO.Laboratories.PagedResultDto<Application.DTO.Posts.PostItemDto>(
                [new Application.DTO.Posts.PostItemDto { Id = PostId, Title = "t", CanDelete = isAdmin }], 1, 1, 20));
        var request = new HttpRequestMessage(HttpMethod.Get, "/public/api/v1/posts?page=0&pageSize=500");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(role, caller));

        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains($"\"canDelete\":{isAdmin.ToString().ToLowerInvariant()}", await response.Content.ReadAsStringAsync());
        // Страница и размер нормализуются: page ≥ 1, pageSize ≤ 50
        _posts.Verify(x => x.GetPostsAsync(It.Is<Application.DTO.Posts.GetPostsRequest>(r => r.Page == 1 && r.PageSize == 50),
            caller, studentScope, isAdmin, It.IsAny<CancellationToken>()), Times.Once);
    }

    private Task<HttpResponseMessage> Delete(Guid postId, string? role, Guid caller)
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, $"/public/api/v1/posts/{postId}");
        if (role is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(role, caller));
        }

        return _client.SendAsync(request);
    }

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

    public void Dispose()
    {
        _client.Dispose();
        _host.Dispose();
    }
}
