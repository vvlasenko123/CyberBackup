using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Forum.Contracts;
using Application.DTO.Calendar;
using Application.DTO.Forum;
using Application.DTO.Laboratories;
using Infrastructure.Exceptions;
using Microsoft.Extensions.Logging;

namespace Application.Abstractions.Services.Forum;

/// <inheritdoc />
public sealed class ForumService : IForumService
{
    internal static readonly ForumNotificationText ReplyNotification =
        new("Новый ответ на форуме", "В вашей теме «{0}» появился новый ответ");
    internal static readonly ForumNotificationText AcceptedForTopicAuthor =
        new("Выбрано решение", "В вашей теме «{0}» отмечен ответ-решение");
    internal static readonly ForumNotificationText AcceptedForReplyAuthor =
        new("Ваш ответ — решение", "Ваш ответ в теме «{0}» отмечен как решение");

    private readonly IForumRepository _repository;
    private readonly IJwtService _jwtService;
    private readonly INotificationPushService _push;
    private readonly TimeProvider _time;
    private readonly ILogger<ForumService> _logger;

    public ForumService(
        IForumRepository repository,
        IJwtService jwtService,
        INotificationPushService push,
        TimeProvider time,
        ILogger<ForumService> logger)
    {
        _repository = repository;
        _jwtService = jwtService;
        _push = push;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task<PagedResultDto<ForumTopicListItemDto>> GetTopicsAsync(GetForumTopicsRequest request, CancellationToken cancellationToken)
    {
        var search = ForumTextRules.NormalizeTitle(request.Search);
        if (search.Length > ForumTextRules.SearchMaxLength)
        {
            throw Invalid($"Поисковый запрос — до {ForumTextRules.SearchMaxLength} символов");
        }

        if (!Enum.IsDefined(request.Status))
        {
            throw Invalid("Неизвестный фильтр темы");
        }

        var normalized = request with
        {
            Search = search.Length == 0 ? null : search,
            Page = Math.Max(1, request.Page),
            PageSize = Math.Clamp(request.PageSize, 1, ForumTextRules.MaxPageSize)
        };

        return _repository.GetTopicsAsync(normalized, ForumTextRules.ToContainsPattern(search), Viewer(), cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ForumTopicDetailDto> GetTopicAsync(Guid topicId, CancellationToken cancellationToken)
        => await _repository.GetTopicAsync(topicId, Viewer(), cancellationToken) ?? throw TopicNotFound();

    /// <inheritdoc />
    public async Task<PagedResultDto<ForumReplyDto>> GetRepliesAsync(Guid topicId, int page, int pageSize, CancellationToken cancellationToken)
        => await _repository.GetRepliesAsync(topicId, Math.Max(1, page),
               Math.Clamp(pageSize, 1, ForumTextRules.MaxPageSize), Viewer(), cancellationToken)
           ?? throw TopicNotFound();

    /// <inheritdoc />
    public async Task<ForumCreatedResponse> CreateTopicAsync(CreateForumTopicRequest request, CancellationToken cancellationToken)
    {
        var title = ForumTextRules.NormalizeTitle(request.Title);
        var body = ForumTextRules.Normalize(request.Body);
        if (title.Length < ForumTextRules.TitleMinLength || title.Length > ForumTextRules.TitleMaxLength)
        {
            throw Invalid($"Заголовок — от {ForumTextRules.TitleMinLength} до {ForumTextRules.TitleMaxLength} символов");
        }

        if (body.Length == 0 || body.Length > ForumTextRules.BodyMaxLength)
        {
            throw Invalid($"Опишите вопрос: до {ForumTextRules.BodyMaxLength} символов");
        }

        if (ForumTextRules.LooksLikeFlag(title) || ForumTextRules.LooksLikeFlag(body))
        {
            throw Invalid("Уберите флаг из темы: её видят все. Решение можно дать ответом со спойлером");
        }

        var viewer = Viewer();
        var id = UUIDNext.Uuid.NewSequential();
        var created = await _repository.CreateTopicAsync(id,
            request with { Title = title, Body = body }, viewer, _time.GetUtcNow(), cancellationToken);
        if (!created)
        {
            throw new BusinessException(ErrorCodes.ForumLaboratoryInvalid, "Выберите лабораторную из списка доступных вам");
        }

        return new ForumCreatedResponse(id);
    }

    /// <inheritdoc />
    public async Task<ForumCreatedResponse> CreateReplyAsync(Guid topicId, CreateForumReplyRequest request, CancellationToken cancellationToken)
    {
        var body = ForumTextRules.Normalize(request.Body);
        if (body.Length == 0 || body.Length > ForumTextRules.BodyMaxLength)
        {
            throw Invalid($"Напишите ответ: до {ForumTextRules.BodyMaxLength} символов");
        }

        // Строка в формате флага всегда уходит под спойлер, даже если автор забыл отметить
        var normalized = request with { Body = body, IsSpoiler = request.IsSpoiler || ForumTextRules.LooksLikeFlag(body) };
        var viewer = Viewer();
        var id = UUIDNext.Uuid.NewSequential();
        var nowUtc = _time.GetUtcNow();
        var result = await _repository.CreateReplyAsync(topicId, id, normalized, viewer, ReplyNotification, nowUtc, cancellationToken);
        if (!result.Created)
        {
            throw TopicNotFound();
        }

        if (result is { NotificationId: { } notificationId, NotifiedUserId: { } recipient, NotificationMessage: { } message })
        {
            await PushAsync(new ForumNotificationRecipient(notificationId, recipient, ReplyNotification.Title, message), nowUtc);
        }

        return new ForumCreatedResponse(id);
    }

    /// <inheritdoc />
    public async Task AcceptReplyAsync(Guid topicId, AcceptForumReplyRequest request, CancellationToken cancellationToken)
    {
        var viewer = Viewer();
        var nowUtc = _time.GetUtcNow();
        var result = await _repository.AcceptReplyAsync(topicId, request.ReplyId, viewer,
            AcceptedForTopicAuthor, AcceptedForReplyAuthor, nowUtc, cancellationToken);

        if (!result.TopicFound)
        {
            throw TopicNotFound();
        }

        if (!result.Allowed)
        {
            throw new BusinessException(ErrorCodes.ForumAcceptForbidden, "Решение отмечают автор темы и преподаватель");
        }

        if (!result.Updated)
        {
            throw new BusinessException(ErrorCodes.ForumReplyNotFound, "Ответ не найден в этой теме или скрыт");
        }

        foreach (var notification in result.Notifications)
        {
            await PushAsync(notification, nowUtc);
        }
    }

    /// <inheritdoc />
    public async Task SetTopicHiddenAsync(Guid topicId, SetForumHiddenRequest request, CancellationToken cancellationToken)
    {
        var viewer = Viewer();
        if (!await _repository.SetTopicHiddenAsync(topicId, request.Hidden, viewer, _time.GetUtcNow(), cancellationToken))
        {
            throw TopicNotFound();
        }

        Audit(request.Hidden ? "hide" : "unhide", "topic", topicId, viewer);
    }

    /// <inheritdoc />
    public async Task DeleteTopicAsync(Guid topicId, CancellationToken cancellationToken)
    {
        var viewer = Viewer();
        if (!await _repository.DeleteTopicAsync(topicId, viewer, _time.GetUtcNow(), cancellationToken))
        {
            throw TopicNotFound();
        }

        Audit("delete", "topic", topicId, viewer);
    }

    /// <inheritdoc />
    public async Task SetReplyHiddenAsync(Guid replyId, SetForumHiddenRequest request, CancellationToken cancellationToken)
    {
        var viewer = Viewer();
        if (!await _repository.SetReplyHiddenAsync(replyId, request.Hidden, viewer, _time.GetUtcNow(), cancellationToken))
        {
            throw ReplyNotFound();
        }

        Audit(request.Hidden ? "hide" : "unhide", "reply", replyId, viewer);
    }

    /// <inheritdoc />
    public async Task DeleteReplyAsync(Guid replyId, CancellationToken cancellationToken)
    {
        var viewer = Viewer();
        if (!await _repository.DeleteReplyAsync(replyId, viewer, _time.GetUtcNow(), cancellationToken))
        {
            throw ReplyNotFound();
        }

        Audit("delete", "reply", replyId, viewer);
    }

    /// <inheritdoc />
    public Task<IReadOnlyCollection<ForumLaboratoryOptionDto>> GetLaboratoryOptionsAsync(CancellationToken cancellationToken)
        => _repository.GetLaboratoryOptionsAsync(Viewer(), cancellationToken);

    private ForumViewer Viewer()
    {
        var user = _jwtService.GetCurrentUser();
        return new ForumViewer(user.UserId, user.Role);
    }

    // Уведомление уже сохранено в БД вместе с ответом; сбой доставки по SignalR не отменяет ответ:
    // колокольчик подгрузит его из истории
    private async Task PushAsync(ForumNotificationRecipient notification, DateTimeOffset nowUtc)
    {
        try
        {
            await _push.SendToUserAsync(notification.UserId,
                new NotificationMessageDto(notification.NotificationId, notification.Title, notification.Message, nowUtc),
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Forum notification {NotificationId} was stored but not pushed", notification.NotificationId);
        }
    }

    // Журнал модерации: только идентификаторы, без текста и персональных данных
    private void Audit(string action, string target, Guid id, ForumViewer viewer) =>
        _logger.LogInformation("Forum moderation: {Action} {Target} {TargetId} by {ModeratorId} ({Role})",
            action, target, id, viewer.UserId, viewer.Role);

    private static BusinessException Invalid(string message) => new(ErrorCodes.ForumInvalid, message);

    private static BusinessException TopicNotFound() =>
        new(ErrorCodes.ForumTopicNotFound, "Тема не найдена: её удалили или скрыли");

    private static BusinessException ReplyNotFound() =>
        new(ErrorCodes.ForumReplyNotFound, "Ответ не найден: его удалили");
}
