using Infrastructure.Exceptions;
using Application.Abstractions.Services.Auth;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.User.Contracts;
using Application.DTO.User;
using Domain.Repositories;
using Domain.User;
using Domain.User.ValueObjects;

namespace Application.Abstractions.Services.User;

/// <inheritdoc />
public sealed class UpdateUserService : IUpdateUserService
{
    private readonly IUserRepository _userRepository;
    private readonly IPasswordHashService _passwordHashService;
    private readonly IRefreshTokenRepository _refreshTokenRepository;
    private readonly IEmailConfirmationService _emailConfirmation;

    public UpdateUserService(
        IUserRepository userRepository,
        IPasswordHashService passwordHashService,
        IRefreshTokenRepository refreshTokenRepository,
        IEmailConfirmationService emailConfirmation)
    {
        _emailConfirmation = emailConfirmation;
        _refreshTokenRepository = refreshTokenRepository;
        _userRepository = userRepository;
        _passwordHashService = passwordHashService;
    }

    /// <inheritdoc />
    public async Task<UserModel?> GetForUpdate(Guid id, CancellationToken cancellationToken)
    {
        return await _userRepository.GetByIdAsync(id, cancellationToken);
    }

    /// <inheritdoc />
    public async Task Update(UpdateUserDto request, CancellationToken cancellationToken)
    {
        var email = new Email(request.Email);

        var emailExists = await _userRepository.ExistsByEmailForAnotherUserAsync(
            request.Id,
            email.Value,
            cancellationToken);

        if (emailExists)
        {
            throw new BusinessException(ErrorCodes.UserEmailTaken, "Пользователь с такой почтой уже существует");
        }

        var user = await _userRepository.GetByIdAsync(
            request.Id,
            cancellationToken);

        if (user is null)
        {
            throw new BusinessException(ErrorCodes.UserNotFound, "Пользователь не найден");
        }

        var password = user.Password;
        var passwordReset = false;

        if (!string.IsNullOrWhiteSpace(request.Password))
        {
            passwordReset = true;
            var passwordHash = _passwordHashService.Hash(request.Password);
            password = new PasswordHash(passwordHash);
        }

        var updatedUser = new UserModel(
            id: user.Id,
            email: email,
            fullName: new FullName(request.FullName),
            password: password,
            role: request.Role,
            isActive: request.IsActive,
            mustChangePassword: request.MustChangePassword,
            createdBy: user.CreatedBy,
            createdAt: user.CreatedAt,
            updatedAt: DateTimeOffset.UtcNow,
            avatarPath: user.AvatarPath,
            avatarUpdatedAt: user.AvatarUpdatedAt,
            phone: user.Phone,
            telegram: user.Telegram,
            vk: user.Vk,
            about: user.About);

        await _userRepository.UpdateUserAsync(updatedUser, cancellationToken);

        // Новый адрес подтверждается письмом на него (CB-20); репозиторий уже снял подтверждение прежнего
        if (!string.Equals(user.Email.Value, email.Value, StringComparison.OrdinalIgnoreCase))
        {
            await _emailConfirmation.TrySendAsync(user.Id, cancellationToken);
        }

        // Блокировка и сброс пароля администратором завершают все сессии пользователя
        if (!request.IsActive || passwordReset)
        {
            await _refreshTokenRepository.RevokeAllForUserAsync(
                user.Id,
                DateTimeOffset.UtcNow,
                null,
                cancellationToken);
        }
    }
}