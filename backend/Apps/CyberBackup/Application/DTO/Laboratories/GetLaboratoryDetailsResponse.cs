using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Детали лабораторной работы для студента
/// </summary>
public sealed record GetLaboratoryDetailsResponse
{
    public Guid Id { get; init; }
    public string Title { get; init; } = string.Empty;
    public string ShortDescription { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Narrative { get; init; } = string.Empty;
    public string Goal { get; init; } = string.Empty;
    public string? EnvironmentUrl { get; init; }
    public string? Credentials { get; init; }
    public LaboratoryDifficulty Difficulty { get; init; }
    public string DifficultyName { get; init; } = string.Empty;
    public string Block { get; init; } = string.Empty;
    public int MaxPoints { get; init; }
    public int EarnedPoints { get; init; }
    public bool HasFlag { get; init; }
    public bool FlagAlreadySubmitted { get; init; }

    /// <summary>
    /// Режим флага работы (CB-18)
    /// </summary>
    public LaboratoryFlagMode FlagMode { get; init; }

    /// <summary>
    /// Формат персонального флага, например <c>NEO{%s}</c>; null для общего флага
    /// </summary>
    public string? FlagTemplate { get; init; }

    /// <summary>
    /// Ключ стенда текущего студента; только для персонального флага, в БД не хранится
    /// </summary>
    public string? StandKey { get; init; }
    public LaboratoryReportStatus ReportStatus { get; init; }
    public bool AllowReportUpload { get; init; }
    public bool CanResubmitReport { get; init; }
    public DateTimeOffset? DeadlineAtUtc { get; init; }
    public IReadOnlyCollection<LaboratoryHintDto> Hints { get; init; } = [];
    public GetMyLaboratoryReportResponse? Report { get; init; }

    /// <summary>
    /// Состояние лимита попыток сдачи флага для текущего студента; null, если у работы нет флага
    /// </summary>
    public FlagAttemptStatus? FlagAttempts { get; init; }

    /// <summary>
    /// Методичка к заданию; null — работа без методички
    /// </summary>
    public LaboratoryManualDto? Manual { get; init; }
}

