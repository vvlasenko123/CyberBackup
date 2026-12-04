namespace Application.DTO.Forum;

/// <summary>
/// Фильтр тем по решённости
/// </summary>
public enum ForumTopicStatusFilter
{
    /// <summary>Все темы</summary>
    All = 0,

    /// <summary>Без принятого ответа</summary>
    Open = 1,

    /// <summary>С принятым ответом</summary>
    Solved = 2
}

/// <summary>
/// Запрос списка тем форума
/// </summary>
public sealed record GetForumTopicsRequest
{
    /// <summary>Поиск по заголовку (подстрока, без учёта регистра)</summary>
    public string? Search { get; init; }

    /// <summary>Только темы этой лабораторной</summary>
    public Guid? LaboratoryId { get; init; }

    /// <summary>Только темы текущего пользователя</summary>
    public bool Mine { get; init; }

    public ForumTopicStatusFilter Status { get; init; } = ForumTopicStatusFilter.All;
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 20;
}

/// <summary>
/// Создание темы
/// </summary>
public sealed record CreateForumTopicRequest
{
    public string Title { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;

    /// <summary>Необязательная привязка к лабораторной (только доступной пользователю)</summary>
    public Guid? LaboratoryId { get; init; }
}

/// <summary>
/// Ответ в теме
/// </summary>
public sealed record CreateForumReplyRequest
{
    public string Body { get; init; } = string.Empty;

    /// <summary>Ответ раскрывает решение: в теме по лабораторной скрыт до сдачи флага или срока</summary>
    public bool IsSpoiler { get; init; }
}

/// <summary>
/// Пометка принятого ответа; <c>null</c> снимает пометку
/// </summary>
public sealed record AcceptForumReplyRequest
{
    public Guid? ReplyId { get; init; }
}

/// <summary>
/// Скрыть или вернуть тему/ответ (модерация)
/// </summary>
public sealed record SetForumHiddenRequest
{
    public bool Hidden { get; init; }
}
