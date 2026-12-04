using Domain.Laboratories.Enums;

namespace Application.DTO.Laboratories;

/// <summary>
/// Запрос матрицы ведомости «студент × работа»: страница студентов (как у ведомости), столбцы — работы преподавателя,
/// назначенные выбранной группе
/// </summary>
public sealed record GetTeacherGradebookMatrixRequest
{
    public string? GroupName { get; init; }
    public string? Search { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 50;
}

/// <summary>
/// Матрица ведомости. Ячейки разрежены: только пары, где есть отчёт или верный флаг; остальные — «не начата»
/// </summary>
public sealed record TeacherGradebookMatrixResponse
{
    public IReadOnlyCollection<GradebookMatrixLaboratoryDto> Laboratories { get; init; } = [];
    public IReadOnlyCollection<GradebookMatrixRowDto> Items { get; init; } = [];
    public int TotalCount { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }

    /// <summary>Работ больше, чем помещается столбцов (<see cref="MaxColumns"/>)</summary>
    public bool LaboratoriesTruncated { get; init; }

    public int MaxColumns { get; init; }
}

/// <summary>
/// Столбец матрицы — работа
/// </summary>
public sealed record GradebookMatrixLaboratoryDto
{
    public Guid LaboratoryId { get; init; }
    public string Title { get; init; } = string.Empty;
    public int MaxPoints { get; init; }
}

/// <summary>
/// Строка матрицы — студент
/// </summary>
public sealed record GradebookMatrixRowDto
{
    public Guid StudentId { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string? GroupName { get; init; }
    public decimal AttendancePercent { get; init; }
    public int LessonsAttended { get; init; }
    public int TotalLessons { get; init; }
    public bool IsExamAllowed { get; init; }
    public bool HasAutomaticGrade { get; init; }
    public int TotalPoints { get; init; }
    public IReadOnlyCollection<GradebookMatrixCellDto> Cells { get; init; } = [];
}

/// <summary>
/// Ячейка матрицы: отчёт студента по работе и верный флаг
/// </summary>
public sealed record GradebookMatrixCellDto
{
    public Guid LaboratoryId { get; init; }
    public Guid? ReportId { get; init; }
    public LaboratoryReportStatus Status { get; init; }
    public int? Points { get; init; }
    public bool FlagSubmitted { get; init; }
}
