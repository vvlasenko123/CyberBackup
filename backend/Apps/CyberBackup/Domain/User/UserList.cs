using Domain.User.Enums;

namespace Domain.User;

/// <summary>
/// Фильтр страницы пользователей (макет m07): поиск по ФИО и почте, роли и группа (студенты группы и её преподаватели)
/// </summary>
/// <param name="Offset">Сколько строк пропустить</param>
/// <param name="Limit">Размер страницы</param>
/// <param name="LikePattern">Шаблон LIKE в нижнем регистре или null</param>
/// <param name="Roles">Роли или null — все</param>
/// <param name="GroupId">Группа или null — все</param>
public sealed record UserListFilter(int Offset, int Limit, string? LikePattern, IReadOnlyCollection<UserRole>? Roles, Guid? GroupId);

/// <summary>
/// Страница пользователей с группами каждого и числом пользователей по ролям без учёта фильтра роли (для вкладок)
/// </summary>
public sealed record UserListPage(
    IReadOnlyCollection<UserModel> Items,
    int TotalCount,
    IReadOnlyDictionary<Guid, IReadOnlyList<string>> GroupNames,
    IReadOnlyDictionary<UserRole, int> RoleCounts);
