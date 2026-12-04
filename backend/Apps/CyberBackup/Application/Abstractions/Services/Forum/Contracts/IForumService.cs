using Application.DTO.Forum;
using Application.DTO.Laboratories;

namespace Application.Abstractions.Services.Forum.Contracts;

/// <summary>
/// Публичный форум: темы видят все вошедшие, отвечают все роли, решение отмечают автор темы
/// и преподаватель, скрывают и удаляют преподаватель, администратор и суперадмин
/// </summary>
public interface IForumService
{
    Task<PagedResultDto<ForumTopicListItemDto>> GetTopicsAsync(GetForumTopicsRequest request, CancellationToken cancellationToken);
    Task<ForumTopicDetailDto> GetTopicAsync(Guid topicId, CancellationToken cancellationToken);
    Task<PagedResultDto<ForumReplyDto>> GetRepliesAsync(Guid topicId, int page, int pageSize, CancellationToken cancellationToken);
    Task<ForumCreatedResponse> CreateTopicAsync(CreateForumTopicRequest request, CancellationToken cancellationToken);
    Task<ForumCreatedResponse> CreateReplyAsync(Guid topicId, CreateForumReplyRequest request, CancellationToken cancellationToken);
    Task AcceptReplyAsync(Guid topicId, AcceptForumReplyRequest request, CancellationToken cancellationToken);
    Task SetTopicHiddenAsync(Guid topicId, SetForumHiddenRequest request, CancellationToken cancellationToken);
    Task DeleteTopicAsync(Guid topicId, CancellationToken cancellationToken);
    Task SetReplyHiddenAsync(Guid replyId, SetForumHiddenRequest request, CancellationToken cancellationToken);
    Task DeleteReplyAsync(Guid replyId, CancellationToken cancellationToken);
    Task<IReadOnlyCollection<ForumLaboratoryOptionDto>> GetLaboratoryOptionsAsync(CancellationToken cancellationToken);
}
