using Domain.User;
using Infrastructure.Core.Services.Contracts.Get;

namespace Application.Abstractions.Services.User.Contracts;

/// <summary>
/// Сервис получения пользователя
/// </summary>
public interface IGetUserService : IGetService<Guid, UserModel>
{
    /// <summary>
    /// Получить всех пользователей
    /// </summary>
    Task<IReadOnlyCollection<UserModel>> GetAll(CancellationToken cancellationToken);

    /// <summary>
    /// Страница пользователей с поиском по ФИО и почте
    /// </summary>
    Task<Application.DTO.Laboratories.PagedResultDto<UserModel>> GetPage(Application.DTO.PageQuery page, string? search,
        CancellationToken cancellationToken);

    /// <summary>
    /// Страница пользователей с фильтрами роли и группы (макет m07), группами строк и счётчиками вкладок
    /// </summary>
    Task<Domain.User.UserListPage> GetListPage(Application.DTO.PageQuery page, string? search,
        IReadOnlyCollection<Domain.User.Enums.UserRole>? roles, Guid? groupId, CancellationToken cancellationToken);
}
