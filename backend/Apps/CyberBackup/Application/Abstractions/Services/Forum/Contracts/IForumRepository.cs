using Application.DTO.Forum;
using Application.DTO.Laboratories;

namespace Application.Abstractions.Services.Forum.Contracts;

/// <summary>
/// Хранилище форума. Каждое правило доступа (видимость скрытого, спойлеры, кто принимает ответ,
/// кто модерирует) проверяется в том же SQL-запросе, что читает или меняет данные
/// </summary>
public interface IForumRepository
{
    /// <summary>Страница тем; <paramref name="titlePattern"/> — уже экранированный шаблон ILIKE или <c>null</c></summary>
    Task<PagedResultDto<ForumTopicListItemDto>> GetTopicsAsync(
        GetForumTopicsRequest request, string? titlePattern, ForumViewer viewer, CancellationToken cancellationToken);

    /// <summary>Тема с правами и принятым ответом; <c>null</c>, если её нет, она удалена или скрыта от пользователя</summary>
    Task<ForumTopicDetailDto?> GetTopicAsync(Guid topicId, ForumViewer viewer, CancellationToken cancellationToken);

    /// <summary>Страница ответов; <c>null</c>, если тема недоступна</summary>
    Task<PagedResultDto<ForumReplyDto>?> GetRepliesAsync(
        Guid topicId, int page, int pageSize, ForumViewer viewer, CancellationToken cancellationToken);

    /// <summary>Создать тему; <c>false</c>, если указанная лабораторная пользователю недоступна</summary>
    Task<bool> CreateTopicAsync(Guid topicId, CreateForumTopicRequest request, ForumViewer viewer,
        DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Записать ответ, сдвинуть активность темы и в том же запросе создать уведомление автору темы</summary>
    Task<ForumReplyCreateResult> CreateReplyAsync(Guid topicId, Guid replyId, CreateForumReplyRequest request,
        ForumViewer viewer, ForumNotificationText notification, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Отметить или снять принятый ответ (автор темы или преподаватель) и уведомить автора темы и автора ответа</summary>
    Task<ForumAcceptResult> AcceptReplyAsync(Guid topicId, Guid? replyId, ForumViewer viewer,
        ForumNotificationText topicAuthorNotification, ForumNotificationText replyAuthorNotification,
        DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Скрыть или вернуть тему (модератор); <c>false</c>, если темы нет</summary>
    Task<bool> SetTopicHiddenAsync(Guid topicId, bool hidden, ForumViewer viewer, DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    /// <summary>Мягко удалить тему (модератор)</summary>
    Task<bool> DeleteTopicAsync(Guid topicId, ForumViewer viewer, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Скрыть или вернуть ответ (модератор); скрытие снимает пометку «решение»</summary>
    Task<bool> SetReplyHiddenAsync(Guid replyId, bool hidden, ForumViewer viewer, DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    /// <summary>Мягко удалить ответ (модератор); снимает пометку «решение»</summary>
    Task<bool> DeleteReplyAsync(Guid replyId, ForumViewer viewer, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Лабораторные, к которым пользователь может привязать тему</summary>
    Task<IReadOnlyCollection<ForumLaboratoryOptionDto>> GetLaboratoryOptionsAsync(ForumViewer viewer,
        CancellationToken cancellationToken);
}
