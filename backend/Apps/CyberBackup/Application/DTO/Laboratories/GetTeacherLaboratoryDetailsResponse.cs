using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Детали лабораторной для преподавателя
/// </summary>
public sealed record GetTeacherLaboratoryDetailsResponse
{
    public bool RestrictToGroups { get; init; }
    public IReadOnlyCollection<Guid> GroupIds { get; init; } = [];
    public Guid Id { get; init; }
    public string Title { get; init; } = string.Empty;
    public string ShortDescription { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Narrative { get; init; } = string.Empty;
    public string Goal { get; init; } = string.Empty;
    public string? EnvironmentUrl { get; init; }
    public string? Credentials { get; init; }
    public LaboratoryDifficulty Difficulty { get; init; }
    public string Block { get; init; } = string.Empty;
    public int MaxPoints { get; init; }
    public bool HasFlag { get; init; }
    public bool HasExpectedFlag { get; init; }

    /// <summary>
    /// Режим флага работы (CB-18)
    /// </summary>
    public LaboratoryFlagMode FlagMode { get; init; }

    /// <summary>
    /// Шаблон персонального флага; null для общего флага
    /// </summary>
    public string? FlagTemplate { get; init; }

    /// <summary>
    /// У работы есть секрет персонального флага; сам секрет — отдельным запросом
    /// </summary>
    public bool HasFlagSecret { get; init; }
    public bool IsPublished { get; init; }
    public int SortOrder { get; init; }
    public DateTimeOffset CreateDateUtc { get; init; }
    public DateTimeOffset? UpdateDateUtc { get; init; }
    public DateTimeOffset? DeleteDateUtc { get; init; }
    public DateTimeOffset? DeadlineAtUtc { get; init; }

    /// <summary>
    /// Работа в архиве с этого момента; null — активна (CB-21)
    /// </summary>
    public DateTimeOffset? ArchivedAtUtc { get; init; }

    /// <summary>
    /// Источник копии и его название для «Скопировано из …» (CB-21)
    /// </summary>
    public Guid? SourceLaboratoryId { get; init; }

    public string? SourceLaboratoryTitle { get; init; }
    public IReadOnlyCollection<LaboratoryHintInputDto> Hints { get; init; } = [];

    /// <summary>
    /// Методичка к заданию; null — работа без методички
    /// </summary>
    public LaboratoryManualDto? Manual { get; init; }
}

