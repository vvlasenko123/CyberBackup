namespace Application.DTO.Laboratories;

/// <summary>
/// Сводка очереди проверки: счётчики вкладок, «ждут дольше N дней» и самая старая работа в очереди.
/// Один агрегирующий запрос — для меню, главной преподавателя и вкладок экрана «Проверка»
/// </summary>
public sealed record TeacherReportSummaryDto
{
    /// <summary>Отправлены или взяты в проверку — ждут решения</summary>
    public int Pending { get; init; }

    /// <summary>Из ждущих: последняя версия старше <see cref="LongWaitDays"/> дней</summary>
    public int PendingLong { get; init; }

    public int Revision { get; init; }
    public int Accepted { get; init; }
    public int Total { get; init; }

    /// <summary>Дата последней версии самой старой ждущей работы</summary>
    public DateTimeOffset? OldestPendingAtUtc { get; init; }

    /// <summary>Порог «долгого ожидания» в днях</summary>
    public int LongWaitDays { get; init; }
}
