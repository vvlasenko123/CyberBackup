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
using Application.Abstractions.Services.Auth;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Groups.Contracts;
using Application.Abstractions.Services.User;
using Application.Abstractions.Services.User.Contracts;
using Application.Abstractions.UseCases.User;
using Application.Abstractions.UseCases.User.Contracts;
using AutoMapper;
using Domain.Repositories;
using Domain.User;
using Domain.User.Enums;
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
/// POST /public/api/v1/user/bulk-import: временный пароль случайный (не личный номер),
/// возвращается один раз в ответе импорта, пользователь обязан сменить его при входе.
/// EXTRA-PERF: все студенты создаются одним вызовом репозитория, письма подтверждения — одной пачкой
/// </summary>
public sealed class BulkImportPasswordTests : IDisposable
{
    private static readonly JwtOptions JwtSettings = new()
    {
        Issuer = "import-tests", Audience = "import-tests", SigningKey = new string('i', 64),
    };

    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<IPasswordHashService> _hasher = new();
    private readonly Mock<IEmailConfirmationService> _confirmation = new();
    private readonly List<UserModel> _created = [];
    private readonly System.Collections.Concurrent.ConcurrentBag<string> _hashedPasswords = [];
    private readonly HashSet<string> _taken = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<IReadOnlyCollection<Guid>> _confirmed = [];
    private Guid? _groupId;
    private bool _groupExists = true;
    private readonly IHost _host;
    private readonly HttpClient _client;

    public BulkImportPasswordTests()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        _users.Setup(x => x.CreateUsersAsync(It.IsAny<IReadOnlyCollection<UserModel>>(), It.IsAny<Guid?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<UserModel> users, Guid? groupId, CancellationToken _) =>
            {
                _groupId = groupId;
                if (!_groupExists) return null;
                var created = users.Where(x => !_taken.Contains(x.Email.Value)).ToList();
                _created.AddRange(created);
                return created.Select(x => x.Id).ToList();
            });
        _confirmation.Setup(x => x.TrySendManyAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .Callback((IReadOnlyCollection<Guid> ids, CancellationToken _) => _confirmed.Add(ids))
            .Returns(Task.CompletedTask);
        _users.Setup(x => x.GetFullNamesByEmailsAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<string> emails, CancellationToken _) => emails
                .Where(_taken.Contains).ToDictionary(x => x.ToLowerInvariant(), _ => "Анна Иванова"));
        _hasher.Setup(x => x.Hash(It.IsAny<string>()))
            .Callback((string password) => _hashedPasswords.Add(password))
            .Returns("bcrypt-hash");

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
                services.AddSingleton(_hasher.Object);
                services.AddScoped<ICreateUserService, CreateUserService>();
                services.AddSingleton(_confirmation.Object);
                services.AddScoped<ICreateUserUseCaseManager, CreateUserUseCaseManager>();
                services.AddScoped<IBulkImportStudentsUseCaseManager, BulkImportStudentsUseCaseManager>();
                services.AddScoped<IPreviewBulkImportUseCaseManager, PreviewBulkImportUseCaseManager>();
                services.AddSingleton(Mock.Of<IGetUserUseCaseManager>());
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
    public async Task Imported_students_get_random_one_time_passwords_not_their_personal_number()
    {
        using var response = await Import("admin", ("1234567", "Иванов Иван"), ("7654321", "Петров Пётр"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var imported = JsonDocument.Parse(await response.Content.ReadAsStringAsync())
            .RootElement.GetProperty("imported").EnumerateArray().ToList();
        Assert.Equal(2, imported.Count);

        var passwords = imported.Select(x => x.GetProperty("password").GetString()!).ToList();
        Assert.All(imported, x => Assert.True(x.GetProperty("success").GetBoolean()));
        Assert.DoesNotContain("1234567", passwords);
        Assert.DoesNotContain("7654321", passwords);
        Assert.All(passwords, p => Assert.True(p.Length >= 12, "Временный пароль короче 12 символов"));
        Assert.Equal(passwords.Count, passwords.Distinct().Count());

        // В базу уходит хэш того же пароля, что показан администратору, и вход требует смены пароля
        Assert.Equal(passwords.Order(), _hashedPasswords.Order());
        Assert.All(_created, user =>
        {
            Assert.Equal(UserRole.Student, user.Role);
            Assert.True(user.MustChangePassword);
        });
        Assert.Equal(["1234567@urfu.ru", "7654321@urfu.ru"], _created.Select(x => x.Email.Value));
        _users.Verify(x => x.CreateUsersAsync(It.IsAny<IReadOnlyCollection<UserModel>>(), null, It.IsAny<CancellationToken>()),
            Times.Once);
        _users.Verify(x => x.CreateUserAsync(It.IsAny<UserModel>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Equal(_created.Select(x => x.Id), Assert.Single(_confirmed));
    }

    [Fact]
    public async Task Taken_duplicate_and_invalid_rows_fail_one_by_one_and_keep_file_order()
    {
        _taken.Add("2222222@urfu.ru");

        using var response = await Import("superadmin", ("1111111", "Иванов Иван"), ("2222222", "Занятый Адрес"),
            ("1111111", "Повтор Номера"), ("3333333", "Плохое<имя>"), ("4444444", "Сидоров Сидор"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var imported = JsonDocument.Parse(await response.Content.ReadAsStringAsync())
            .RootElement.GetProperty("imported").EnumerateArray().ToList();
        Assert.Equal(["Иванов Иван", "Занятый Адрес", "Повтор Номера", "Плохое<имя>", "Сидоров Сидор"],
            imported.Select(x => x.GetProperty("fullName").GetString()));
        Assert.Equal([true, false, false, false, true], imported.Select(x => x.GetProperty("success").GetBoolean()));
        Assert.Equal("user.email_taken", imported[1].GetProperty("error").GetProperty("code").GetString());
        Assert.Equal("user.email_taken", imported[2].GetProperty("error").GetProperty("code").GetString());
        Assert.Equal("full_name.invalid", imported[3].GetProperty("error").GetProperty("code").GetString());
        Assert.All(imported.Where(x => !x.GetProperty("success").GetBoolean()),
            x => Assert.False(x.TryGetProperty("password", out _)));
        Assert.Equal(["1111111@urfu.ru", "4444444@urfu.ru"], _created.Select(x => x.Email.Value));
        Assert.Equal(3, _hashedPasswords.Count);
    }

    [Fact]
    public async Task Students_go_to_the_requested_group_and_a_missing_group_creates_nobody()
    {
        var group = Guid.NewGuid();
        using (var ok = await Import("admin", group, ("1234567", "Иванов Иван")))
        {
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            Assert.Equal(group, _groupId);
        }

        _groupExists = false;
        _created.Clear();
        _confirmed.Clear();
        using var missing = await Import("admin", Guid.NewGuid(), ("7654321", "Петров Пётр"));

        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("group.not_found",
            JsonDocument.Parse(await missing.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString());
        Assert.Empty(_created);
        Assert.Empty(_confirmed);
    }

    [Fact]
    public async Task File_with_too_many_students_is_refused_before_hashing()
    {
        var students = Enumerable.Range(0, IBulkImportStudentsUseCaseManager.MaxStudents + 1)
            .Select(i => ((1_000_000 + i).ToString(), $"Студент Номер{(char)('а' + i % 30)}")).ToArray();

        using var response = await Import("admin", students);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("user_import.too_large",
            JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString());
        Assert.Empty(_hashedPasswords);
    }

    [Theory]
    [InlineData("student")]
    [InlineData("teacher")]
    public async Task Only_admins_can_import(string role)
    {
        using var response = await Import(role, ("1234567", "Иванов Иван"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(_created);
    }

    [Fact]
    public async Task Preview_checks_every_row_and_creates_nothing()
    {
        _taken.Add("2222222@urfu.ru");

        using var response = await Preview("admin", ("1111111", "Абрамов Кирилл Олегович"), ("2222222", "Гусева Полина"),
            ("1111111", "Абрамов Кирилл"), ("3333333", "  "));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var rows = json.RootElement.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(["ready", "taken", "duplicate"], rows.Take(3).Select(x => x.GetProperty("status").GetString()));
        Assert.Equal("1111111@urfu.ru", rows[0].GetProperty("email").GetString());
        Assert.Equal(1, rows[0].GetProperty("row").GetInt32());
        Assert.Equal("Анна Иванова", rows[1].GetProperty("takenBy").GetString());
        Assert.Equal(1, json.RootElement.GetProperty("ready").GetInt32());
        Assert.Equal(rows.Count - 1, json.RootElement.GetProperty("skipped").GetInt32());
        // Предпросмотр ничего не пишет: ни пользователей, ни паролей, ни писем
        _users.Verify(x => x.CreateUsersAsync(It.IsAny<IReadOnlyCollection<UserModel>>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty(_hashedPasswords);
        Assert.Empty(_confirmed);
    }

    [Theory]
    [InlineData("student")]
    [InlineData("teacher")]
    public async Task Only_admins_can_preview_an_import(string role)
    {
        using var response = await Preview(role, ("1234567", "Иванов Иван"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        _users.Verify(x => x.GetFullNamesByEmailsAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Preview_of_a_file_without_students_is_400()
    {
        using var response = await Preview("admin");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("user_import.no_students", await response.Content.ReadAsStringAsync());
    }

    private Task<HttpResponseMessage> Import(string role, params (string Number, string FullName)[] students)
        => Import(role, null, students);

    private Task<HttpResponseMessage> Import(string role, Guid? groupId, params (string Number, string FullName)[] students)
        => Send("/public/api/v1/user/bulk-import", role, groupId, students);

    private Task<HttpResponseMessage> Preview(string role, params (string Number, string FullName)[] students)
        => Send("/public/api/v1/user/bulk-import/preview", role, null, students);

    private Task<HttpResponseMessage> Send(string path, string role, Guid? groupId, params (string Number, string FullName)[] students)
    {
        var rtf = new StringBuilder(@"{\rtf1 ");
        var row = 1;
        foreach (var (number, fullName) in students)
        {
            rtf.Append($@"{row++}\cell {number}\cell {fullName}\cell\row ");
        }

        rtf.Append('}');
        var file = new ByteArrayContent(Encoding.GetEncoding(1251).GetBytes(rtf.ToString()));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/rtf");
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new MultipartFormDataContent { { file, "file", "students.rtf" } },
        };
        if (groupId is not null)
        {
            ((MultipartFormDataContent)request.Content).Add(new StringContent(groupId.Value.ToString()), "groupId");
        }
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(role));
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
