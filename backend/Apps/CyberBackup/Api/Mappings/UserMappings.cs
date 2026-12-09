using Api.Controllers.Models.Request;
using Api.Controllers.Models.Response;
using Application.DTO.Auth;
using Application.DTO.User;
using Domain.User;

namespace Api.Mappings;

/// <summary>
/// Явное отображение пользователей: запросы → DTO, <see cref="UserModel"/> → <see cref="UserResponse"/>
/// </summary>
public static class UserMappings
{
    /// <summary>Запрос создания → DTO создания пользователя</summary>
    public static UserDto ToDto(this CreateUserRequest request) => new()
    {
        Email = request.Email,
        FullName = request.FullName,
        Password = request.Password,
        Role = request.Role
    };

    /// <summary>Запрос изменения → DTO изменения; идентификатор берётся из маршрута</summary>
    public static UpdateUserDto ToDto(this UpdateUserRequest request, Guid id) => new()
    {
        Id = id,
        Email = request.Email,
        FullName = request.FullName,
        Password = request.Password,
        Role = request.Role,
        IsActive = request.IsActive,
        MustChangePassword = request.MustChangePassword
    };

    /// <summary>Запрос смены пароля → DTO смены пароля</summary>
    public static ChangePasswordDto ToDto(this ChangePasswordRequest request) => new()
    {
        CurrentPassword = request.CurrentPassword,
        NewPassword = request.NewPassword
    };

    /// <summary>
    /// Пользователь → ответ API. Value objects отдаются строкой (<c>email</c>, <c>fullName</c>, <c>phone</c>),
    /// пароль и путь аватара в ответ не попадают
    /// </summary>
    public static UserResponse ToResponse(this UserModel user) => new(
        user.Id,
        user.Email.Value,
        user.FullName.Value,
        user.Role,
        user.IsActive,
        user.MustChangePassword,
        user.CreatedBy,
        user.CreatedAt,
        user.UpdatedAt,
        user.AvatarUpdatedAt,
        user.Phone?.Value,
        user.Telegram,
        user.Vk,
        user.About);

    /// <summary>Пользователи → ответы API в том же порядке</summary>
    public static IReadOnlyCollection<UserResponse> ToResponses(this IEnumerable<UserModel> users) =>
        users.Select(ToResponse).ToList();
}
