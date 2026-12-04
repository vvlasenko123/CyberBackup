using Application.DTO.Groups;

namespace Application.Abstractions.Services.Groups.Contracts;

/// <summary>
/// Сервис управления группами
/// </summary>
public interface IGroupService
{
    /// <summary>Получить группы преподавателя (для администратора — все группы).</summary>
    Task<IReadOnlyCollection<GetGroupListItemDto>> GetTeacherGroupsAsync(Guid teacherId, bool includeAll, CancellationToken cancellationToken);

    /// <summary>Получить список всех групп</summary>
    Task<IReadOnlyCollection<GetGroupListItemDto>> GetGroupsAsync(CancellationToken cancellationToken);

    /// <summary>Страница групп</summary>
    Task<Application.DTO.Laboratories.PagedResultDto<GetGroupListItemDto>> GetGroupsPageAsync(Application.DTO.PageQuery page, CancellationToken cancellationToken);

    /// <summary>Получить детали группы</summary>
    Task<GetGroupDetailsResponse> GetGroupDetailsAsync(Guid groupId, CancellationToken cancellationToken);

    /// <summary>Создать группу</summary>
    Task<Guid> CreateGroupAsync(CreateGroupRequest request, CancellationToken cancellationToken);

    /// <summary>Переименовать группу</summary>
    Task RenameGroupAsync(Guid groupId, string name, CancellationToken cancellationToken);

    /// <summary>Удалить группу</summary>
    Task DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken);

    /// <summary>Получить студентов, не состоящих ни в одной группе</summary>
    Task<IReadOnlyCollection<GroupMemberDto>> GetUngroupedStudentsAsync(CancellationToken cancellationToken);

    /// <summary>Страница студентов без группы с поиском</summary>
    Task<Application.DTO.Laboratories.PagedResultDto<GroupMemberDto>> GetUngroupedStudentsPageAsync(Application.DTO.PageQuery page, string? search,
        CancellationToken cancellationToken);

    /// <summary>Добавить студента в группу</summary>
    Task AddStudentToGroupAsync(Guid groupId, Guid userId, CancellationToken cancellationToken);

    /// <summary>Добавить нескольких студентов в группу</summary>
    Task AddStudentsToGroupAsync(Guid groupId, IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);

    /// <summary>Убрать студента из группы</summary>
    Task RemoveStudentFromGroupAsync(Guid groupId, Guid userId, CancellationToken cancellationToken);

    /// <summary>Назначить преподавателя на группу</summary>
    Task AddTeacherToGroupAsync(Guid groupId, Guid userId, CancellationToken cancellationToken);

    /// <summary>Назначить нескольких преподавателей на группу</summary>
    Task AddTeachersToGroupAsync(Guid groupId, IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);

    /// <summary>Снять преподавателя с группы</summary>
    Task RemoveTeacherFromGroupAsync(Guid groupId, Guid userId, CancellationToken cancellationToken);

    /// <summary>Работы, назначенные группе, со сроками и долей сдавших (макет m13)</summary>
    Task<IReadOnlyCollection<GroupLaboratoryDto>> GetGroupLaboratoriesAsync(Guid groupId, CancellationToken cancellationToken);
}
