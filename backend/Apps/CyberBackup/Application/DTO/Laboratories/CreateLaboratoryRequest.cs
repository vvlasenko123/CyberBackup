using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Запрос создания лабораторной
/// </summary>
public record CreateLaboratoryRequest
{
    public IReadOnlyCollection<Guid>? GroupIds { get; init; }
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
    public string? ExpectedFlag { get; init; }

    /// <summary>
    /// Режим флага: общий (по умолчанию) или персональный (CB-18)
    /// </summary>
    public LaboratoryFlagMode FlagMode { get; init; } = LaboratoryFlagMode.Static;

    /// <summary>
    /// Шаблон персонального флага с одним <c>%s</c>, например <c>NEO{%s}</c>; пусто — шаблон по умолчанию
    /// </summary>
    public string? FlagTemplate { get; init; }
    public bool IsPublished { get; init; }
    public int SortOrder { get; init; }
    public IReadOnlyCollection<LaboratoryHintInputDto> Hints { get; init; } = [];
    public DateTimeOffset? DeadlineAtUtc { get; init; }
}

