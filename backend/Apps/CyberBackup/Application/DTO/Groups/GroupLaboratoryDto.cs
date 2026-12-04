namespace Application.DTO.Groups;

/// <summary>
/// Работа, назначенная группе (макет m13): срок и как идёт сдача у студентов группы
/// </summary>
public sealed record GroupLaboratoryDto
{
    public Guid LaboratoryId { get; init; }
    public string Title { get; init; } = string.Empty;
    public DateTimeOffset? DeadlineAtUtc { get; init; }
    public bool IsPublished { get; init; }
    /// <summary>true — работа открыта всем группам, а не назначена этой явно</summary>
    public bool AssignedToAll { get; init; }
    /// <summary>Студентов в группе</summary>
    public int Students { get; init; }
    /// <summary>Студентов группы, отправивших отчёт (на проверке, на правках или принят)</summary>
    public int Submitted { get; init; }
    /// <summary>Студентов группы с принятым отчётом</summary>
    public int Accepted { get; init; }
}
