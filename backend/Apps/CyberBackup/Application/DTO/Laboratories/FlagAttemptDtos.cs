namespace Application.DTO.Laboratories;

/// <summary>
/// Окно, в котором считаются неверные попытки сдачи флага
/// </summary>
/// <param name="NowUtc">Текущий момент; им же помечается новая попытка</param>
/// <param name="SinceUtc">Начало окна: учитываются попытки строго позже</param>
/// <param name="MaxFailedAttempts">Лимит и одновременно сколько последних неверных попыток нужно прочитать</param>
public sealed record FlagAttemptWindow(DateTimeOffset NowUtc, DateTimeOffset SinceUtc, int MaxFailedAttempts);

/// <summary>
/// История попыток студента по работе, нужная лимиту
/// </summary>
/// <param name="IsSolved">Верный флаг уже сдан: дальше лимит не действует</param>
/// <param name="RecentFailedAttemptsUtc">Время последних неверных попыток в окне, не больше лимита, от новых к старым</param>
public sealed record FlagAttemptHistory(bool IsSolved, IReadOnlyList<DateTimeOffset> RecentFailedAttemptsUtc)
{
    /// <summary>
    /// Истории нет: попыток не было
    /// </summary>
    public static FlagAttemptHistory Empty { get; } = new(false, []);

    /// <summary>
    /// История после ещё одной неверной попытки
    /// </summary>
    public FlagAttemptHistory WithFailedAttempt(DateTimeOffset attemptedAtUtc)
    {
        var result = this with { RecentFailedAttemptsUtc = [attemptedAtUtc, .. RecentFailedAttemptsUtc] };

        return result;
    }
}

/// <summary>
/// Попытка сдачи флага для записи в журнал
/// </summary>
/// <param name="SubmittedFlagHash">Хэш присланного значения</param>
/// <param name="SubmittedFlagMasked">Маска присланного значения для преподавателя</param>
/// <param name="IsCorrect">Флаг верный</param>
/// <param name="ForeignFlagOwnerId">Сдан персональный флаг другого студента (CB-18)</param>
public sealed record FlagAttemptRecord(
    string SubmittedFlagHash,
    string SubmittedFlagMasked,
    bool IsCorrect,
    Guid? ForeignFlagOwnerId = null);

/// <summary>
/// Итог атомарной записи попытки
/// </summary>
/// <param name="Recorded">Попытка записана; false — лимит исчерпан и попытка отклонена</param>
/// <param name="HistoryBefore">История до этой попытки, прочитанная под блокировкой</param>
/// <param name="EarnedPoints">Баллы за работу с учётом подсказок, если попытка записана</param>
public sealed record FlagAttemptRecordResult(bool Recorded, FlagAttemptHistory HistoryBefore, int EarnedPoints);

/// <summary>
/// Состояние лимита попыток сдачи флага для экрана работы
/// </summary>
public sealed record FlagAttemptStatus
{
    /// <summary>
    /// Лимит неверных попыток в окне
    /// </summary>
    public int MaxAttempts { get; init; }

    /// <summary>
    /// Сколько неверных попыток осталось; null — лимит не действует, флаг уже принят
    /// </summary>
    public int? RemainingAttempts { get; init; }

    /// <summary>
    /// Сдача временно заблокирована
    /// </summary>
    public bool IsLocked { get; init; }

    /// <summary>
    /// Через сколько секунд снова можно сдавать; null, если блокировки нет
    /// </summary>
    public int? RetryAfterSeconds { get; init; }

    /// <summary>
    /// Когда снимется блокировка; null, если блокировки нет
    /// </summary>
    public DateTimeOffset? UnlockAtUtc { get; init; }
}
