using Application.DTO.Laboratories;
using Application.DTO.Posts;

namespace Application.Abstractions.Services.Posts.Contracts;

/// <summary>
/// Репозиторий постов (лента новостей)
/// </summary>
public interface IPostRepository
{
    /// <summary>
    /// Получить список постов с пагинацией и фильтром по категории.
    /// Для студента возвращаются только посты администраторов и преподавателей его групп.
    /// Признак <see cref="PostItemDto.CanDelete"/> считается тем же условием, что и удаление.
    /// </summary>
    Task<PagedResultDto<PostItemDto>> GetPostsAsync(
        GetPostsRequest request,
        Guid currentUserId,
        bool filterByStudentTeachers,
        bool isAdmin,
        CancellationToken cancellationToken);

    /// <summary>
    /// Создать пост
    /// </summary>
    Task<Guid> CreatePostAsync(Guid authorId, CreatePostRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Удалить пост, если текущий пользователь — его автор или администратор
    /// </summary>
    /// <returns>false, если поста нет или он чужой</returns>
    Task<bool> DeletePostAsync(Guid postId, Guid currentUserId, bool isAdmin, CancellationToken cancellationToken);
}
