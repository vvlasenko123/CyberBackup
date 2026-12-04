using Application.Abstractions.Services.Auth.Contracts;
using Dapper;
using Domain.Repositories;
using Domain.User;
using Domain.User.Enums;
using Domain.User.ValueObjects;
using Infrastructure.Database.Connection.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Security.Auth.Admin.Constants;
using Security.Auth.Admin.Options;

namespace Infrastructure.Seeds;

/// <summary>
/// Seed суперадминистратора
/// </summary>
/// <summary>
/// Создаёт суперадминистратора из конфигурации, если его ещё нет. Проверка и вставка идут под advisory-блокировкой:
/// у <c>users.email</c> нет уникального индекса, и экземпляры API, одновременно стартующие на пустой базе,
/// иначе создавали по суперадминистратору каждый (найдено проверкой обновления 04.12.2026)
/// </summary>
public sealed class SuperAdminSeedHostedService : IHostedService
{
    /// <summary>
    /// Ключ advisory-блокировки сида («CBSEEDSA»)
    /// </summary>
    internal const long SeedLockKey = 0x4342_5345_4544_5341;

    /// <summary>
    /// Провайдер сервисов
    /// </summary>
    private readonly IServiceProvider _serviceProvider;

    /// <summary>
    /// Настройки суперадминистратора
    /// </summary>
    private readonly SuperAdminOptions _options;

    /// <summary>
    /// Логгер
    /// </summary>
    private readonly ILogger<SuperAdminSeedHostedService> _logger;

    public SuperAdminSeedHostedService(
        IServiceProvider serviceProvider,
        IOptions<SuperAdminOptions> options,
        ILogger<SuperAdminSeedHostedService> logger)
    {
        _serviceProvider = serviceProvider;
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>
    /// Запуск seed
    /// </summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = _serviceProvider.CreateScope();

        var userRepository = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var passwordHashService = scope.ServiceProvider.GetRequiredService<IPasswordHashService>();
        var database = scope.ServiceProvider.GetRequiredService<IAsyncDbConnection>();

        var email = new Email(_options.Email);

        await using var lockConnection = await database.CreateConnectionAsync(cancellationToken);
        await lockConnection.ExecuteAsync(new CommandDefinition(
            "SELECT pg_advisory_lock(@Key)", new { Key = SeedLockKey }, commandTimeout: 0, cancellationToken: cancellationToken));

        try
        {
            await SeedAsync(userRepository, passwordHashService, email, cancellationToken);
        }
        finally
        {
            // Соединение возвращается в пул: блокировку сессии снимаем явно
            await lockConnection.ExecuteAsync(new CommandDefinition(
                "SELECT pg_advisory_unlock(@Key)", new { Key = SeedLockKey }, cancellationToken: CancellationToken.None));
        }
    }

    private async Task SeedAsync(
        IUserRepository userRepository,
        IPasswordHashService passwordHashService,
        Email email,
        CancellationToken cancellationToken)
    {
        var exists = await userRepository.ExistsByEmailAsync(email.Value, cancellationToken);

        if (exists)
        {
            _logger.LogInformation("Администратор уже было создан, завершение сида");
            return;
        }

        var nowUtc = DateTimeOffset.UtcNow;
        var userId = UUIDNext.Uuid.NewSequential();
        var passwordHash = passwordHashService.Hash(_options.Password);

        var user = new UserModel(
            id: userId,
            email: email,
            fullName: new FullName(_options.FullName),
            password: new PasswordHash(passwordHash),
            role: UserRole.SuperAdmin,
            isActive: true,
            mustChangePassword: false,
            createdBy: null,
            createdAt: nowUtc,
            updatedAt: nowUtc,
            avatarPath: null,
            avatarUpdatedAt: null,
            phone: null,
            telegram: null,
            vk: null);

        await userRepository.CreateUserAsync(user, cancellationToken);
        // Адрес суперадминистратора задан в конфигурации стенда и подтверждения письмом не требует
        await userRepository.MarkEmailConfirmedAsync(userId, nowUtc, cancellationToken);

        _logger.LogInformation("Администратор создан");
    }

    /// <summary>
    /// Остановка seed
    /// </summary>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}