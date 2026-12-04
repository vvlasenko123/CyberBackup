using Domain.Questions.Enums;

namespace Application.DTO.Questions;

/// <summary>
/// Детали вопроса с историей переписки
/// </summary>
public sealed record QuestionDetailDto
{
    public Guid Id { get; init; }
    public string StudentFullName { get; init; } = string.Empty;
    public string? StudentGroupName { get; init; }
    public Guid? LaboratoryId { get; init; }
    public string? LaboratoryTitle { get; init; }
    /// <summary>Работа и её состояние у автора вопроса (макет m15); null — вопрос без привязки или работа удалена</summary>
    public QuestionLaboratoryDto? Laboratory { get; init; }
    public string Description { get; init; } = string.Empty;
    public QuestionStatus Status { get; init; }
    public DateTimeOffset CreatedAtUtc { get; init; }
    /// <summary>Сообщения чата в хронологическом порядке</summary>
    public IReadOnlyCollection<QuestionReplyDto> Messages { get; init; } = [];
}

/// <summary>
/// Работа, к которой привязан вопрос, глазами того, кто отвечает: срок, сдан ли флаг и отчёт автора вопроса
/// </summary>
public sealed record QuestionLaboratoryDto
{
    public Guid Id { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Block { get; init; } = string.Empty;
    public DateTimeOffset? DeadlineAtUtc { get; init; }
    public bool HasFlag { get; init; }
    public bool FlagSubmitted { get; init; }
    public Guid? ReportId { get; init; }
    public int? ReportStatus { get; init; }
}
