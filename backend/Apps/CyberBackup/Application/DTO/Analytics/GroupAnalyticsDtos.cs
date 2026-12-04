namespace Application.DTO.Analytics;

/// <summary>
/// Период аналитики группы: даты включительно, в UTC. Без дат — последние 12 недель по сегодняшний день.
/// </summary>
public sealed record GetGroupAnalyticsRequest
{
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
}

/// <summary>Нормализованный период: [FromUtc; ToUtcExclusive).</summary>
public sealed record AnalyticsPeriod(DateOnly From, DateOnly To)
{
    public DateTimeOffset FromUtc => new(From.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
    public DateTimeOffset ToUtcExclusive => new(To.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
}

/// <summary>Аналитика успеваемости группы для преподавателя.</summary>
public sealed record GroupAnalyticsResponse
{
    public Guid GroupId { get; init; }
    public string GroupName { get; init; } = string.Empty;
    public DateOnly From { get; init; }
    public DateOnly To { get; init; }
    public GroupAnalyticsSummaryDto Summary { get; init; } = new();
    public IReadOnlyCollection<ScoreBucketDto> Distribution { get; init; } = [];
    public IReadOnlyCollection<WeeklyActivityDto> Weekly { get; init; } = [];

    /// <summary>Работы группы, сначала проблемные: наименьшая доля сдачи, затем наибольшее среднее число попыток флага.</summary>
    public IReadOnlyCollection<LaboratoryAnalyticsDto> Laboratories { get; init; } = [];
}

/// <summary>Сводка группы на текущий момент (как в ведомости).</summary>
public sealed record GroupAnalyticsSummaryDto
{
    public int StudentCount { get; init; }
    public int LaboratoryCount { get; init; }

    /// <summary>Сумма максимальных баллов работ группы.</summary>
    public int MaxPossiblePoints { get; init; }

    /// <summary>Средний суммарный балл студента по принятым отчётам; null — в группе нет студентов.</summary>
    public decimal? AveragePoints { get; init; }

    /// <summary>Доля принятых работ от «студенты × работы», %; null — нет студентов или работ.</summary>
    public decimal? CompletionPercent { get; init; }

    public int ExamAllowedCount { get; init; }

    /// <summary>Сумма посещённых занятий студентов группы.</summary>
    public int LessonsAttended { get; init; }

    /// <summary>Сумма плановых занятий студентов группы.</summary>
    public int TotalLessons { get; init; }

    /// <summary>Посещённые / плановые, %; null при нуле плановых — «нет данных».</summary>
    public decimal? AttendancePercent { get; init; }

    /// <summary>Сколько студентов имеют ненулевое число плановых занятий.</summary>
    public int StudentsWithAttendance { get; init; }
}

/// <summary>Корзина распределения суммарных баллов: [From; To] включительно.</summary>
public sealed record ScoreBucketDto
{
    public int From { get; init; }
    public int To { get; init; }
    public int StudentCount { get; init; }
}

/// <summary>Активность за неделю (неделя с понедельника, UTC).</summary>
public sealed record WeeklyActivityDto
{
    public DateOnly WeekStart { get; init; }

    /// <summary>Загруженные версии отчётов.</summary>
    public int Submitted { get; init; }

    /// <summary>Принятые отчёты (по дате проверки).</summary>
    public int Accepted { get; init; }

    /// <summary>Отчёты, отправленные на доработку (по дате проверки).</summary>
    public int RevisionRequested { get; init; }

    /// <summary>Верно сданные флаги.</summary>
    public int FlagsSolved { get; init; }
}

/// <summary>Показатели одной работы в группе.</summary>
public sealed record LaboratoryAnalyticsDto
{
    public Guid LaboratoryId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Block { get; init; } = string.Empty;
    public int MaxPoints { get; init; }
    public bool HasFlag { get; init; }
    public DateTimeOffset? DeadlineAtUtc { get; init; }

    /// <summary>Студенты с принятым отчётом.</summary>
    public int AcceptedCount { get; init; }

    /// <summary>Студенты, отправившие отчёт хотя бы раз.</summary>
    public int SubmittedCount { get; init; }

    /// <summary>Доля студентов группы с принятым отчётом, %; null — в группе нет студентов.</summary>
    public decimal? CompletionPercent { get; init; }

    public decimal? AveragePoints { get; init; }

    /// <summary>Отчёты, сейчас ожидающие доработки.</summary>
    public int RevisionRequiredCount { get; init; }

    /// <summary>Сколько раз версии отчётов возвращались на доработку.</summary>
    public int RevisionRoundCount { get; init; }

    public int FlagAttemptCount { get; init; }

    /// <summary>Попыток флага на студента, который пробовал сдать; null — попыток нет.</summary>
    public decimal? AverageFlagAttempts { get; init; }

    public int FlagSolvedCount { get; init; }
    public int HintOpenCount { get; init; }
    public int HintStudentCount { get; init; }
}
