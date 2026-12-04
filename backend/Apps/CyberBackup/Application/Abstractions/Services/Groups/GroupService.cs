using Infrastructure.Exceptions;
using Application.Abstractions.Services.Groups.Contracts;
using Application.DTO.Groups;

namespace Application.Abstractions.Services.Groups;

/// <inheritdoc />
public sealed class GroupService : IGroupService
{
    private readonly IGroupRepository _repository;

    public GroupService(IGroupRepository repository)
    {
        _repository = repository;
    }

    /// <inheritdoc />
    public Task<IReadOnlyCollection<GetGroupListItemDto>> GetTeacherGroupsAsync(Guid teacherId, bool includeAll, CancellationToken cancellationToken)
        => _repository.GetTeacherGroupsAsync(teacherId, includeAll, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyCollection<GetGroupListItemDto>> GetGroupsAsync(CancellationToken cancellationToken)
        => _repository.GetGroupsAsync(cancellationToken);

    /// <inheritdoc />
    public Task<Application.DTO.Laboratories.PagedResultDto<GetGroupListItemDto>> GetGroupsPageAsync(Application.DTO.PageQuery page, CancellationToken cancellationToken)
        => _repository.GetGroupsPageAsync(page, cancellationToken);

    /// <inheritdoc />
    public async Task<GetGroupDetailsResponse> GetGroupDetailsAsync(Guid groupId, CancellationToken cancellationToken)
    {
        var result = await _repository.GetGroupDetailsAsync(groupId, cancellationToken);

        if (result is null)
            throw new GroupException(ErrorCodes.GroupNotFound, "Группа не найдена");

        return result;
    }

    /// <inheritdoc />
    public Task<Guid> CreateGroupAsync(CreateGroupRequest request, CancellationToken cancellationToken)
        => _repository.CreateGroupAsync(ValidateName(request.Name), cancellationToken);

    /// <inheritdoc />
    public Task RenameGroupAsync(Guid groupId, string name, CancellationToken cancellationToken)
        => _repository.RenameGroupAsync(groupId, ValidateName(name), cancellationToken);

    private static string ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new GroupException(ErrorCodes.GroupNameRequired, "Название группы не может быть пустым");

        var trimmed = name.Trim();
        if (trimmed.Length > 255)
            throw new GroupException(ErrorCodes.GroupNameTooLong, "Название группы слишком длинное");

        return trimmed;
    }

    /// <inheritdoc />
    public Task DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken)
        => _repository.DeleteGroupAsync(groupId, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyCollection<GroupMemberDto>> GetUngroupedStudentsAsync(CancellationToken cancellationToken)
        => _repository.GetUngroupedStudentsAsync(cancellationToken);

    /// <inheritdoc />
    public Task<Application.DTO.Laboratories.PagedResultDto<GroupMemberDto>> GetUngroupedStudentsPageAsync(Application.DTO.PageQuery page, string? search,
        CancellationToken cancellationToken)
        => _repository.GetUngroupedStudentsPageAsync(page, Application.DTO.PageQuery.LikePattern(Application.DTO.PageQuery.Search(search)), cancellationToken);

    /// <inheritdoc />
    public Task AddStudentToGroupAsync(Guid groupId, Guid userId, CancellationToken cancellationToken)
        => _repository.AddStudentToGroupAsync(groupId, userId, cancellationToken);

    /// <inheritdoc />
    public Task AddStudentsToGroupAsync(Guid groupId, IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
        => _repository.AddStudentsToGroupAsync(groupId, userIds, cancellationToken);

    /// <inheritdoc />
    public Task RemoveStudentFromGroupAsync(Guid groupId, Guid userId, CancellationToken cancellationToken)
        => _repository.RemoveStudentFromGroupAsync(groupId, userId, cancellationToken);

    /// <inheritdoc />
    public Task AddTeacherToGroupAsync(Guid groupId, Guid userId, CancellationToken cancellationToken)
        => _repository.AddTeacherToGroupAsync(groupId, userId, cancellationToken);

    /// <inheritdoc />
    public Task AddTeachersToGroupAsync(Guid groupId, IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
        => _repository.AddTeachersToGroupAsync(groupId, userIds, cancellationToken);

    /// <inheritdoc />
    public Task RemoveTeacherFromGroupAsync(Guid groupId, Guid userId, CancellationToken cancellationToken)
        => _repository.RemoveTeacherFromGroupAsync(groupId, userId, cancellationToken);

    /// <summary>Сколько работ показывает вкладка группы: больше на одном экране не читается</summary>
    internal const int GroupLaboratoryLimit = 200;

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<GroupLaboratoryDto>> GetGroupLaboratoriesAsync(Guid groupId, CancellationToken cancellationToken)
        => await _repository.GetGroupLaboratoriesAsync(groupId, GroupLaboratoryLimit, cancellationToken)
           ?? throw new GroupException(ErrorCodes.GroupNotFound, "Группа не найдена");
}
