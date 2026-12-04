using Application.Abstractions.Services.Auth;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.UseCases.Auth.Contracts;
using Application.DTO.Auth;
using Domain.Repositories;
using Domain.User;
using Domain.User.Enums;
using Domain.User.ValueObjects;

namespace Application.Abstractions.UseCases.Auth.Register;

/// <inheritdoc />
/// <remarks>
/// Саморегистрация всегда создаёт студента: роль из запроса не принимается.
/// Токен при регистрации не выдаётся — пользователь входит обычным входом.
/// </remarks>
public sealed class RegisterUseCaseManager : IRegisterUseCaseManager
{
    private readonly IUserRepository _userRepository;
    private readonly IPasswordHashService _passwordHashService;
    private readonly IEmailConfirmationService _emailConfirmation;

    public RegisterUseCaseManager(
        IUserRepository userRepository,
        IPasswordHashService passwordHashService,
        IEmailConfirmationService emailConfirmation)
    {
        _emailConfirmation = emailConfirmation;
        _userRepository = userRepository;
        _passwordHashService = passwordHashService;
    }

    /// <inheritdoc />
    public async Task<RegisterResultDto> Execute(
        RegisterRequestDto request,
        CancellationToken cancellationToken)
    {
        var email = new Email(request.Email);
        var fullName = new FullName(request.FullName);

        // Хэш считается и для занятого адреса, чтобы время ответа его не выдавало
        var passwordHash = _passwordHashService.Hash(request.Password);

        if (await _userRepository.ExistsByEmailAsync(email.Value, cancellationToken))
        {
            return new RegisterResultDto(Created: false);
        }

        var nowUtc = DateTimeOffset.UtcNow;

        var user = new UserModel(
            id: UUIDNext.Uuid.NewSequential(),
            email: email,
            fullName: fullName,
            password: new PasswordHash(passwordHash),
            role: UserRole.Student,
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

        await _userRepository.CreateUserAsync(user, cancellationToken);
        // Новый адрес подтверждается письмом (CB-20); ответ клиенту остаётся одинаковым для занятого адреса
        await _emailConfirmation.TrySendAsync(user.Id, cancellationToken);

        return new RegisterResultDto(Created: true);
    }
}
