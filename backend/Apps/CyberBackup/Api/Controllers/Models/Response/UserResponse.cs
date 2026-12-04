using Domain.User.Enums;

namespace Api.Controllers.Models.Response;

/// <summary>
/// Ответ с пользователем
/// </summary>
public sealed record UserResponse(
    Guid Id,
    string Email,
    string FullName,
    UserRole Role,
    bool IsActive,
    bool MustChangePassword,
    Guid? CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? AvatarUpdatedAt,
    string? Phone,
    string? Telegram,
    string? Vk,
    string? About);
/// <summary>
/// Строка списка пользователей (макет m07): поля пользователя и его группы (студента — где учится, преподавателя — где ведёт)
/// </summary>
public sealed record UserListItemResponse(
    Guid Id,
    string Email,
    string FullName,
    UserRole Role,
    bool IsActive,
    bool MustChangePassword,
    Guid? CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? AvatarUpdatedAt,
    string? Phone,
    string? Telegram,
    string? Vk,
    string? About,
    IReadOnlyList<string> GroupNames)
{
    /// <summary>Строка из ответа пользователя и его групп</summary>
    public UserListItemResponse(UserResponse user, IReadOnlyList<string> groupNames) : this(user.Id, user.Email,
        user.FullName, user.Role, user.IsActive, user.MustChangePassword, user.CreatedBy, user.CreatedAt, user.UpdatedAt,
        user.AvatarUpdatedAt, user.Phone, user.Telegram, user.Vk, user.About, groupNames)
    {
    }
}

/// <summary>Сколько пользователей каждой роли подходит под поиск и группу (вкладки «Все / Студенты / …»)</summary>
public sealed record UserRoleCountsResponse(int Student, int Teacher, int Admin);

/// <summary>Страница списка пользователей со счётчиками ролей</summary>
public sealed record UserListResponse(
    IReadOnlyCollection<UserListItemResponse> Items,
    int TotalCount,
    int Page,
    int PageSize,
    UserRoleCountsResponse RoleCounts);
