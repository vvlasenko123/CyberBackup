using Domain.User.Enums;

namespace Application.DTO.Forum;

/// <summary>
/// Тема в списке
/// </summary>
public record ForumTopicListItemDto
{
    public Guid Id { get; init; }
    public string Title { get; init; } = string.Empty;

    /// <summary>Начало текста темы (до 200 символов)</summary>
    public string Excerpt { get; init; } = string.Empty;

    public string AuthorFullName { get; init; } = string.Empty;
    public UserRole AuthorRole { get; init; }
    public bool IsMine { get; init; }
    public Guid? LaboratoryId { get; init; }
    public string? LaboratoryTitle { get; init; }
    public bool IsSolved { get; init; }

    /// <summary>Скрыта модератором (видят модераторы и автор)</summary>
    public bool IsHidden { get; init; }

    /// <summary>Неудалённые ответы, включая скрытые (они показываются заглушкой)</summary>
    public int ReplyCount { get; init; }

    public DateTimeOffset CreatedAtUtc { get; init; }
    public DateTimeOffset LastActivityAtUtc { get; init; }
}

/// <summary>
/// Тема целиком: текст и права текущего пользователя
/// </summary>
public sealed record ForumTopicDetailDto : ForumTopicListItemDto
{
    public string Body { get; init; } = string.Empty;
    public Guid? AcceptedReplyId { get; init; }

    /// <summary>Спойлеры открыты: работа сдана, срок прошёл, тема без работы или пользователь — преподаватель/админ</summary>
    public bool SpoilersUnlocked { get; init; }

    public bool CanReply { get; init; }
    public bool CanAccept { get; init; }
    public bool CanModerate { get; init; }

    /// <summary>Принятый ответ (по тем же правилам видимости, что и в списке ответов)</summary>
    public ForumReplyDto? AcceptedReply { get; init; }
}

/// <summary>
/// Ответ в теме
/// </summary>
public sealed record ForumReplyDto
{
    public Guid Id { get; init; }
    public string AuthorFullName { get; init; } = string.Empty;
    public UserRole AuthorRole { get; init; }
    public bool IsMine { get; init; }

    /// <summary>Текст; <c>null</c>, если ответ скрыт модератором или закрыт как спойлер для текущего пользователя</summary>
    public string? Body { get; init; }

    public bool IsSpoiler { get; init; }

    /// <summary>Спойлер закрыт сервером: текст не отдан</summary>
    public bool SpoilerLocked { get; init; }

    public bool IsHidden { get; init; }
    public bool IsAccepted { get; init; }
    public DateTimeOffset CreatedAtUtc { get; init; }
}

/// <summary>
/// Лабораторная, к которой пользователь может привязать тему
/// </summary>
public sealed record ForumLaboratoryOptionDto
{
    public Guid Id { get; init; }
    public string Title { get; init; } = string.Empty;
}

/// <summary>
/// Идентификатор созданной темы или ответа
/// </summary>
public sealed record ForumCreatedResponse(Guid Id);

/// <summary>
/// Кто смотрит форум: права считаются из роли, проверяются в SQL
/// </summary>
public sealed record ForumViewer(Guid UserId, UserRole Role)
{
    public bool IsStudent => Role == UserRole.Student;
    public bool IsTeacher => Role == UserRole.Teacher;
    public bool IsAdmin => Role is UserRole.Admin or UserRole.SuperAdmin;

    /// <summary>Скрывают и удаляют преподаватель, администратор и суперадмин</summary>
    public bool IsModerator => IsTeacher || IsAdmin;
}

/// <summary>
/// Текст уведомления: <c>{0}</c> в шаблоне заменяется заголовком темы в SQL
/// </summary>
public sealed record ForumNotificationText(string Title, string MessageTemplate);

/// <summary>
/// Итог записи ответа
/// </summary>
public sealed record ForumReplyCreateResult(bool Created, Guid? NotificationId, Guid? NotifiedUserId, string? NotificationMessage);

/// <summary>
/// Итог пометки принятого ответа
/// </summary>
public sealed record ForumAcceptResult(
    bool TopicFound,
    bool Allowed,
    bool Updated,
    IReadOnlyList<ForumNotificationRecipient> Notifications);

/// <summary>
/// Созданное уведомление для отправки через SignalR
/// </summary>
public sealed record ForumNotificationRecipient(Guid NotificationId, Guid UserId, string Title, string Message);
