using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.User.Contracts;
using Application.Abstractions.UseCases.User.Contracts;
using Domain.User;
using Domain.User.Enums;

namespace Application.Abstractions.UseCases.User;

/// <inheritdoc />
public sealed class GetUserUseCaseManager : IGetUserUseCaseManager
{
    private readonly IGetUserService _getUserService;
    private readonly IJwtService _jwtService;

    public GetUserUseCaseManager(IGetUserService getUserService, IJwtService jwtService)
    {
        _getUserService = getUserService;
        _jwtService = jwtService;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Карточку с почтой и контактами видит сам пользователь, администратор и суперадмин.
    /// Для остальных чужая карточка неотличима от несуществующей (null → 404), без запроса в базу.
    /// </remarks>
    public async Task<UserModel?> Execute(Guid id, CancellationToken cancellationToken)
    {
        var currentUser = _jwtService.GetCurrentUser();
        var isAdmin = currentUser.Role is UserRole.Admin or UserRole.SuperAdmin;

        if (!isAdmin && currentUser.UserId != id)
        {
            return null;
        }

        return await _getUserService.Get(id, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<UserModel>> Execute(CancellationToken cancellationToken)
    {
        return await _getUserService.GetAll(cancellationToken);
    }

    /// <inheritdoc />
    public Task<Application.DTO.Laboratories.PagedResultDto<UserModel>> Execute(Application.DTO.PageQuery page,
        string? search, CancellationToken cancellationToken) => _getUserService.GetPage(page, search, cancellationToken);

    /// <inheritdoc />
    public Task<Domain.User.UserListPage> Execute(Application.DTO.PageQuery page, string? search,
        IReadOnlyCollection<Domain.User.Enums.UserRole>? roles, Guid? groupId, CancellationToken cancellationToken) =>
        _getUserService.GetListPage(page, search, roles, groupId, cancellationToken);
}
