using System.Diagnostics.Metrics;

namespace Application.Observability;

/// <summary>
/// CB-11: бизнес-метрики через System.Diagnostics.Metrics. Без подписчика (OpenTelemetry выключен) запись ничего не стоит.
/// Метки — только значения из короткого закрытого списка: без идентификаторов, адресов и текста флагов
/// </summary>
public static class CyberMetrics
{
    /// <summary>Имя Meter: его подключает OpenTelemetry (<c>AddMeter</c>)</summary>
    public const string MeterName = "CyberBackup";

    /// <summary>Общий Meter приложения (инструменты Api создаются из него же)</summary>
    public static readonly Meter Meter = new(MeterName, "1.0");

    private static readonly Counter<long> FlagSubmissions = Meter.CreateCounter<long>(
        "cyber.flag.submissions", unit: "{submission}",
        description: "Сдачи флага по результату: correct, incorrect, foreign (чужой персональный флаг), rate_limited");

    private static readonly Counter<long> ReportUploads = Meter.CreateCounter<long>(
        "cyber.report.uploads", unit: "{upload}",
        description: "Загрузки отчётов студентами по результату: accepted, rejected (файл не прошёл проверку)");

    private static readonly Counter<long> EmailSends = Meter.CreateCounter<long>(
        "cyber.email.sends", unit: "{email}",
        description: "Отправки писем из очереди по результату: sent, retry, failed, expired");

    private static long _outboxQueued = -1;

    static CyberMetrics()
    {
        // Значение обновляет фоновый обработчик очереди; до первого замера ряд не публикуется
        Meter.CreateObservableGauge(
            "cyber.email.outbox.queued",
            ObserveOutboxQueued,
            unit: "{email}",
            description: "Писем в очереди (pending + processing)");
    }

    /// <summary>Результаты сдачи флага (значения метки result)</summary>
    public static class FlagResults
    {
        /// <summary>Верный флаг</summary>
        public const string Correct = "correct";
        /// <summary>Неверный флаг</summary>
        public const string Incorrect = "incorrect";
        /// <summary>Персональный флаг другого студента</summary>
        public const string Foreign = "foreign";
        /// <summary>Отказ по лимиту попыток</summary>
        public const string RateLimited = "rate_limited";
    }

    /// <summary>Результаты отправки письма (значения метки result)</summary>
    public static class EmailResults
    {
        /// <summary>Принято SMTP-сервером</summary>
        public const string Sent = "sent";
        /// <summary>Ошибка, письмо вернулось в очередь</summary>
        public const string Retry = "retry";
        /// <summary>Ошибка после последней попытки</summary>
        public const string Failed = "failed";
        /// <summary>Ссылка в письме истекла до отправки</summary>
        public const string Expired = "expired";
    }

    /// <summary>Учесть сдачу флага</summary>
    public static void FlagSubmitted(string result) =>
        FlagSubmissions.Add(1, new KeyValuePair<string, object?>("result", result));

    /// <summary>Учесть загрузку отчёта</summary>
    public static void ReportUploaded(bool accepted) =>
        ReportUploads.Add(1, new KeyValuePair<string, object?>("result", accepted ? "accepted" : "rejected"));

    /// <summary>Учесть результат отправки письма</summary>
    public static void EmailProcessed(string result) =>
        EmailSends.Add(1, new KeyValuePair<string, object?>("result", result));

    /// <summary>Запомнить размер очереди писем для наблюдаемого показателя</summary>
    public static void SetOutboxQueued(long count) => Interlocked.Exchange(ref _outboxQueued, Math.Max(0, count));

    private static IEnumerable<Measurement<long>> ObserveOutboxQueued()
    {
        var value = Interlocked.Read(ref _outboxQueued);
        return value >= 0 ? [new Measurement<long>(value)] : [];
    }
}
