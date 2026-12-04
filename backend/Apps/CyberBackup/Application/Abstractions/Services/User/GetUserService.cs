using Application.Abstractions.Services.User.Contracts;
using Domain.Repositories;
using Domain.User;

namespace Application.Abstractions.Services.User;

/// <inheritdoc />
public sealed class GetUserService : IGetUserService
{
    private readonly IUserRepository _userRepository;

    public GetUserService(IUserRepository userRepository)
    {
        _userRepository = userRepository;
    }

    /// <inheritdoc />
    public async Task<UserModel?> Get(Guid request, CancellationToken cancellationToken)
    {
        return await _userRepository.GetByIdAsync(request, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<UserModel>> GetAll(CancellationToken cancellationToken)
    {
        return await _userRepository.GetAllAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Application.DTO.Laboratories.PagedResultDto<UserModel>> GetPage(Application.DTO.PageQuery page,
        string? search, CancellationToken cancellationToken)
    {
        var (items, total) = await _userRepository.GetPageAsync(page.Offset, page.PageSize,
            Application.DTO.PageQuery.LikePattern(Application.DTO.PageQuery.Search(search)), cancellationToken);
        return new(items, total, page.Page, page.PageSize);
    }

    /// <inheritdoc />
    public Task<Domain.User.UserListPage> GetListPage(Application.DTO.PageQuery page, string? search,
        IReadOnlyCollection<Domain.User.Enums.UserRole>? roles, Guid? groupId, CancellationToken cancellationToken) =>
        _userRepository.GetListPageAsync(new Domain.User.UserListFilter(page.Offset, page.PageSize,
            Application.DTO.PageQuery.LikePattern(Application.DTO.PageQuery.Search(search)), roles, groupId), cancellationToken);
}
