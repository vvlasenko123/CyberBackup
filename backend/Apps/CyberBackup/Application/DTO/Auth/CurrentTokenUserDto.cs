using Domain.User.Enums;

namespace Application.DTO.Auth;

/// <summary>
/// Данные текущего пользователя из токена
/// </summary>
/// <param name="SessionId">Идентификатор auth-сессии (claim <c>sid</c>), если он есть в токене.</param>
public sealed record CurrentTokenUserDto(
    Guid UserId,
    UserRole Role,
    Guid? SessionId = null);