using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Элемент списка лабораторных для преподавателя
/// </summary>
public sealed record TeacherLaboratoryListItemDto
{
    public Guid Id { get; init; }
    public string Title { get; init; } = string.Empty;
    public string ShortDescription { get; init; } = string.Empty;
    public LaboratoryDifficulty Difficulty { get; init; }
    public string Block { get; init; } = string.Empty;
    public int MaxPoints { get; init; }
    public bool HasFlag { get; init; }

    /// <summary>
    /// Режим флага (CB-18): при копировании персонального флага спрашивается, что делать с секретом
    /// </summary>
    public LaboratoryFlagMode FlagMode { get; init; }

    public DateTimeOffset? DeadlineAtUtc { get; init; }

    /// <summary>
    /// Работа в архиве с этого момента; null — активна (CB-21)
    /// </summary>
    public DateTimeOffset? ArchivedAtUtc { get; init; }

    /// <summary>
    /// Работа скопирована из этой (CB-21)
    /// </summary>
    public Guid? SourceLaboratoryId { get; init; }
    public bool IsPublished { get; init; }
    public int SortOrder { get; init; }
    public DateTimeOffset CreateDateUtc { get; init; }
    public DateTimeOffset? UpdateDateUtc { get; init; }
}

