using Domain.User;
using Infrastructure.Core.UseCases.Contracts.Get;

namespace Application.Abstractions.UseCases.User.Contracts;

/// <summary>
/// Менеджер получения пользователя.
/// </summary>
public interface IGetUserUseCaseManager : IGetUseCase<Guid, UserModel>
{
    /// <summary>
    /// Получить всех пользователей
    /// </summary>
    Task<IReadOnlyCollection<UserModel>> Execute(CancellationToken cancellationToken);

    /// <summary>
    /// Страница пользователей с поиском по ФИО и почте
    /// </summary>
    Task<Application.DTO.Laboratories.PagedResultDto<UserModel>> Execute(Application.DTO.PageQuery page, string? search,
        CancellationToken cancellationToken);

    /// <summary>
    /// Страница пользователей с фильтрами роли и группы, группами строк и счётчиками вкладок
    /// </summary>
    Task<Domain.User.UserListPage> Execute(Application.DTO.PageQuery page, string? search,
        IReadOnlyCollection<Domain.User.Enums.UserRole>? roles, Guid? groupId, CancellationToken cancellationToken);
}
