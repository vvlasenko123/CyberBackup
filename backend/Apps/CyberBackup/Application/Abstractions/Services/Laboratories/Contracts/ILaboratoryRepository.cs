using Application.DTO.Laboratories;

namespace Application.Abstractions.Services.Laboratories.Contracts;

/// <summary>
/// Репозиторий лабораторных работ
/// </summary>
public interface ILaboratoryRepository
{
    Task<bool> CanAccessLaboratoryAsync(Guid studentId, Guid laboratoryId, CancellationToken cancellationToken);
    Task<IReadOnlyCollection<Guid>> GetStudentIdsForLaboratoryAsync(Guid laboratoryId, Guid teacherId, CancellationToken cancellationToken);
    /// <summary>
    /// Получить список лабораторных работ для студента
    /// </summary>
    Task<PagedResultDto<GetLaboratoryListItemDto>> GetStudentLaboratoriesAsync(
        Guid studentId,
        GetLaboratoryListRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// Получить детали лабораторной работы для студента
    /// </summary>
    Task<GetLaboratoryDetailsResponse?> GetStudentLaboratoryDetailsAsync(
        Guid studentId,
        Guid laboratoryId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Открыть подсказку лабораторной работы
    /// </summary>
    Task<OpenLaboratoryHintResponse?> OpenHintAsync(
        Guid studentId,
        Guid laboratoryId,
        Guid hintId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Атомарно сохранить попытку сдачи флага одним запросом: под блокировкой пары «студент — работа» прочитать
    /// историю попыток в окне и записать попытку, только если флаг уже сдан или неверных попыток в окне
    /// меньше <see cref="FlagAttemptWindow.MaxFailedAttempts"/>. Параллельные запросы одной пары выполняются
    /// по очереди, поэтому лимит нельзя обойти
    /// </summary>
    Task<FlagAttemptRecordResult> SubmitFlagAttemptAsync(
        Guid studentId,
        Guid laboratoryId,
        FlagAttemptRecord attempt,
        FlagAttemptWindow window,
        CancellationToken cancellationToken);

    /// <summary>
    /// История попыток сдачи флага в окне без блокировки — для показа состояния лимита
    /// </summary>
    Task<FlagAttemptHistory> GetFlagAttemptHistoryAsync(
        Guid studentId,
        Guid laboratoryId,
        FlagAttemptWindow window,
        CancellationToken cancellationToken);

    /// <summary>
    /// Загрузить отчет по лабораторной работе
    /// </summary>
    Task<UploadLaboratoryReportResponse> UploadReportAsync(
        Guid studentId,
        Guid laboratoryId,
        SavedLaboratoryReportFileDto file,
        CancellationToken cancellationToken);

    /// <summary>
    /// Получить отчет студента по лабораторной работе
    /// </summary>
    Task<GetMyLaboratoryReportResponse?> GetMyReportAsync(
        Guid studentId,
        Guid laboratoryId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Получить прогресс студента
    /// </summary>
    Task<GetMyProgressResponse> GetMyProgressAsync(
        Guid studentId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Получить ведомость студента
    /// </summary>
    Task<GetMyGradebookResponse?> GetMyGradebookAsync(
        Guid studentId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Получить рейтинг группы студента
    /// </summary>
    Task<GetGroupLeaderboardResponse> GetGroupLeaderboardAsync(
        Guid studentId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Получить список лабораторных работ для преподавателя
    /// </summary>
    Task<PagedResultDto<TeacherLaboratoryListItemDto>> GetTeacherLaboratoriesAsync(
        GetTeacherLaboratoryListRequest request,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken);

    /// <summary>
    /// Получить детали лабораторной работы для преподавателя
    /// </summary>
    Task<GetTeacherLaboratoryDetailsResponse?> GetTeacherLaboratoryDetailsAsync(
        Guid laboratoryId,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken);

    /// <summary>
    /// Получить ожидаемый хэш флага лабораторной работы
    /// </summary>
    Task<string?> GetExpectedFlagHashAsync(
        Guid laboratoryId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Создать лабораторную работу
    /// </summary>
    Task<Guid> CreateLaboratoryAsync(
        Guid laboratoryId,
        CreateLaboratoryRequest request,
        string? expectedFlagHash,
        LaboratoryFlagWrite flag,
        Guid teacherId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Обновить лабораторную работу
    /// </summary>
    Task UpdateLaboratoryAsync(
        Guid laboratoryId,
        UpdateLaboratoryRequest request,
        string? expectedFlagHash,
        bool updateFlagHash,
        LaboratoryFlagWrite flag,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken);

    /// <summary>
    /// Настройки флага работы без проверки владения — для проверки присланного флага
    /// </summary>
    Task<LaboratoryFlagSettings?> GetFlagSettingsAsync(Guid laboratoryId, CancellationToken cancellationToken);

    /// <summary>
    /// Настройки флага неудалённой работы автора (или любой работы для администратора); null — работы нет или она чужая
    /// </summary>
    Task<LaboratoryFlagSettings?> GetTeacherFlagSettingsAsync(
        Guid laboratoryId,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken);

    /// <summary>
    /// Заменить секрет персонального флага неудалённой работы автора; false — работы нет, она чужая или не персональная
    /// </summary>
    Task<bool> ReplaceFlagSecretAsync(
        Guid laboratoryId,
        Guid teacherId,
        bool includeAll,
        string secretProtected,
        CancellationToken cancellationToken);

    /// <summary>
    /// Студенты, чей персональный флаг мог быть сдан: открывшие работу и состоящие в группах, которым она доступна,
    /// кроме <paramref name="excludeStudentId"/>. Один запрос
    /// </summary>
    Task<IReadOnlyCollection<Guid>> GetFlagCandidateStudentIdsAsync(
        Guid laboratoryId,
        Guid excludeStudentId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Автор работы, её название и имена студентов — для уведомления о сдаче чужого флага
    /// </summary>
    Task<ForeignFlagNotificationContext?> GetForeignFlagNotificationContextAsync(
        Guid laboratoryId,
        Guid studentId,
        Guid ownerId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Страница попыток сдать чужой флаг по работе автора, новые сверху; null — работы нет или она чужая
    /// </summary>
    Task<PagedResultDto<ForeignFlagAttemptDto>?> GetForeignFlagAttemptsAsync(
        Guid laboratoryId,
        Guid teacherId,
        bool includeAll,
        GetForeignFlagAttemptsRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// Получить список отчетов студентов для преподавателя
    /// </summary>
    Task<PagedResultDto<TeacherReportListItemDto>> GetTeacherReportsAsync(
        GetTeacherReportListRequest request,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken);

    /// <summary>
    /// Сводка очереди проверки по тем же правам и фильтрам, что и список отчетов
    /// </summary>
    Task<TeacherReportSummaryDto> GetTeacherReportSummaryAsync(
        GetTeacherReportSummaryRequest request,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken);

    /// <summary>
    /// Получить детали отчета студента для преподавателя
    /// </summary>
    Task<GetTeacherReportDetailsResponse?> GetTeacherReportDetailsAsync(
        Guid reportId,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken);

    /// <summary>
    /// Получить файл версии отчёта для студента (только свои)
    /// </summary>
    Task<LaboratoryReportFileDto?> GetStudentReportFileAsync(
        Guid studentId,
        Guid laboratoryId,
        Guid versionId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Получить файл версии отчета
    /// </summary>
    Task<LaboratoryReportFileDto?> GetReportFileAsync(
        Guid reportId,
        Guid versionId,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken);

    /// <summary>
    /// Проверить отчет студента
    /// </summary>
    Task<ReviewLaboratoryReportResponse> ReviewReportAsync(
        Guid teacherId,
        bool includeAll,
        Guid reportId,
        ReviewLaboratoryReportRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// Получить ведомость студентов для преподавателя
    /// </summary>
    Task<PagedResultDto<TeacherGradebookItemDto>> GetTeacherGradebookAsync(
        GetTeacherGradebookRequest request,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken);

    /// <summary>
    /// Матрица ведомости «студент × работа» для преподавателя (права — как у ведомости)
    /// </summary>
    Task<TeacherGradebookMatrixResponse> GetTeacherGradebookMatrixAsync(
        GetTeacherGradebookMatrixRequest request,
        Guid teacherId,
        bool includeAll,
        CancellationToken cancellationToken);

    /// <summary>
    /// Обновить запись ведомости студента
    /// </summary>
    Task<TeacherGradebookItemDto> UpdateGradebookAsync(
        Guid teacherId,
        Guid studentId,
        UpdateTeacherGradebookRequest request,
        bool includeAll,
        CancellationToken cancellationToken);

    /// <summary>
    /// Получить идентификаторы студентов в группах преподавателя
    /// </summary>
    Task<IReadOnlyCollection<Guid>> GetStudentIdsForTeacherAsync(Guid teacherId, CancellationToken cancellationToken);

    /// <summary>
    /// Получить идентификаторы преподавателей, привязанных к группам студента
    /// </summary>
    Task<IReadOnlyCollection<Guid>> GetTeacherIdsForStudentAsync(Guid studentId, CancellationToken cancellationToken);

    /// <summary>
    /// Получить название лабораторной работы
    /// </summary>
    Task<string?> GetLaboratoryTitleAsync(Guid laboratoryId, CancellationToken cancellationToken);

    /// <summary>
    /// Получить данные ведомости для экспорта, не больше <paramref name="limit"/> строк
    /// </summary>
    Task<IReadOnlyCollection<GradebookExportRowDto>> GetTeacherGradebookForExportAsync(
        Guid teacherId,
        bool includeAll,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>
    /// Получить список уникальных блоков лабораторных работ преподавателя
    /// </summary>
    Task<IReadOnlyCollection<string>> GetDistinctBlocksAsync(Guid teacherId, bool includeAll, CancellationToken cancellationToken);

    /// <summary>
    /// Сроки работ в окне: студенту — опубликованные и назначенные его группам, преподавателю — свои и назначенные
    /// его группам, администратору — все (кроме удалённых и архивных); не больше <paramref name="limit"/> строк
    /// </summary>
    Task<IReadOnlyCollection<LaboratoryDeadlineDto>> GetDeadlinesAsync(Guid userId, Domain.User.Enums.UserRole role,
        DateTimeOffset from, DateTimeOffset to, int limit, CancellationToken cancellationToken);
}
