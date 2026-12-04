using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Forum.Contracts;
using Application.DTO.Auth;
using Application.DTO.Calendar;
using Application.DTO.Forum;
using Application.DTO.Laboratories;
using Domain.User.Enums;

namespace Tests.Support;

/// <summary>
/// Текущий пользователь, которого тест задаёт напрямую
/// </summary>
internal sealed class FixedJwtService : IJwtService
{
    public Guid UserId { get; set; } = Guid.NewGuid();
    public UserRole Role { get; set; } = UserRole.Student;

    public GeneratedAccessTokenDto GenerateAccessToken(TokenUserDataDto userData) => throw new NotSupportedException();

    public CurrentTokenUserDto GetCurrentUser() => new(UserId, Role);
}

/// <summary>
/// Доставка уведомлений в память; может имитировать сбой SignalR
/// </summary>
internal sealed class RecordingPushService : INotificationPushService
{
    public List<(Guid UserId, NotificationMessageDto Message)> Sent { get; } = [];
    public bool Fail { get; set; }

    public Task SendToUserAsync(Guid userId, NotificationMessageDto notification, CancellationToken cancellationToken)
    {
        if (Fail)
        {
            throw new InvalidOperationException("hub is down");
        }

        Sent.Add((userId, notification));
        return Task.CompletedTask;
    }
}

/// <summary>
/// Репозиторий форума: запоминает вызовы и отдаёт заданные тестом результаты.
/// Правила доступа в SQL проверяет backend/Tests/Forum.Checks на PostgreSQL
/// </summary>
internal sealed class FakeForumRepository : IForumRepository
{
    public List<(Guid Id, CreateForumTopicRequest Request, ForumViewer Viewer)> CreatedTopics { get; } = [];
    public List<(Guid TopicId, CreateForumReplyRequest Request, ForumViewer Viewer)> CreatedReplies { get; } = [];
    public (GetForumTopicsRequest Request, string? Pattern, ForumViewer Viewer)? LastTopicsQuery { get; private set; }
    public (int Page, int PageSize)? LastRepliesPage { get; private set; }
    public bool LaboratoryAccessible { get; set; } = true;
    public ForumReplyCreateResult ReplyResult { get; set; } = new(true, null, null, null);
    public ForumAcceptResult AcceptResult { get; set; } = new(true, true, true, []);
    public bool ModerationResult { get; set; } = true;
    public ForumTopicDetailDto? Topic { get; set; }

    public Task<PagedResultDto<ForumTopicListItemDto>> GetTopicsAsync(GetForumTopicsRequest request, string? titlePattern,
        ForumViewer viewer, CancellationToken cancellationToken)
    {
        LastTopicsQuery = (request, titlePattern, viewer);
        return Task.FromResult(new PagedResultDto<ForumTopicListItemDto>([], 0, request.Page, request.PageSize));
    }

    public Task<ForumTopicDetailDto?> GetTopicAsync(Guid topicId, ForumViewer viewer, CancellationToken cancellationToken)
        => Task.FromResult(Topic);

    public Task<PagedResultDto<ForumReplyDto>?> GetRepliesAsync(Guid topicId, int page, int pageSize, ForumViewer viewer,
        CancellationToken cancellationToken)
    {
        LastRepliesPage = (page, pageSize);
        return Task.FromResult<PagedResultDto<ForumReplyDto>?>(Topic is null
            ? null
            : new PagedResultDto<ForumReplyDto>([], 0, page, pageSize));
    }

    public Task<bool> CreateTopicAsync(Guid topicId, CreateForumTopicRequest request, ForumViewer viewer,
        DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        var created = request.LaboratoryId is null || LaboratoryAccessible;
        if (created)
        {
            CreatedTopics.Add((topicId, request, viewer));
        }

        return Task.FromResult(created);
    }

    public Task<ForumReplyCreateResult> CreateReplyAsync(Guid topicId, Guid replyId, CreateForumReplyRequest request,
        ForumViewer viewer, ForumNotificationText notification, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        if (ReplyResult.Created)
        {
            CreatedReplies.Add((topicId, request, viewer));
        }

        return Task.FromResult(ReplyResult);
    }

    public Task<ForumAcceptResult> AcceptReplyAsync(Guid topicId, Guid? replyId, ForumViewer viewer,
        ForumNotificationText topicAuthorNotification, ForumNotificationText replyAuthorNotification,
        DateTimeOffset nowUtc, CancellationToken cancellationToken)
        => Task.FromResult(AcceptResult);

    public Task<bool> SetTopicHiddenAsync(Guid topicId, bool hidden, ForumViewer viewer, DateTimeOffset nowUtc,
        CancellationToken cancellationToken) => Task.FromResult(ModerationResult);

    public Task<bool> DeleteTopicAsync(Guid topicId, ForumViewer viewer, DateTimeOffset nowUtc, CancellationToken cancellationToken)
        => Task.FromResult(ModerationResult);

    public Task<bool> SetReplyHiddenAsync(Guid replyId, bool hidden, ForumViewer viewer, DateTimeOffset nowUtc,
        CancellationToken cancellationToken) => Task.FromResult(ModerationResult);

    public Task<bool> DeleteReplyAsync(Guid replyId, ForumViewer viewer, DateTimeOffset nowUtc, CancellationToken cancellationToken)
        => Task.FromResult(ModerationResult);

    public Task<IReadOnlyCollection<ForumLaboratoryOptionDto>> GetLaboratoryOptionsAsync(ForumViewer viewer,
        CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyCollection<ForumLaboratoryOptionDto>>([]);
}
