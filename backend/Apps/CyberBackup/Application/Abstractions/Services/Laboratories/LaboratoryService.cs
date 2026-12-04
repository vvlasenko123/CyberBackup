using Infrastructure.Exceptions;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Files;
using Application.Abstractions.Services.Groups.Contracts;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.Abstractions.Services.Posts.Contracts;
using Application.DTO.Auth;
using Application.DTO.Calendar;
using Application.DTO.Laboratories;
using Application.DTO.Posts;
using ClosedXML.Excel;
using Domain.Calendar;
using Domain.Laboratories.Enums;
using Domain.Posts.Enums;
using Domain.Repositories;
using Domain.User.Enums;
using Application.Observability;

namespace Application.Abstractions.Services.Laboratories;

/// <inheritdoc />
public sealed class LaboratoryService : ILaboratoryService
{
    private const long MaxReportFileSizeBytes = 10 * 1024 * 1024;

    // Отчёт — только PDF и DOCX (как в подсказке на экране сдачи); тип проверяется по содержимому
    private static readonly HashSet<string> AllowedReportExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf",
        ".docx"
    };

    private readonly IGroupRepository _groups;
    private readonly ILaboratoryRepository _repository;
    private readonly ILaboratoryReportFileStorage _fileStorage;
    private readonly ILaboratoryFlagHashService _flagHashService;
    private readonly ILaboratoryFlagVerifier _flagVerifier;
    private readonly IFlagAttemptLimiter _flagAttemptLimiter;
    private readonly IJwtService _jwtService;
    private readonly INotificationPushService _notificationPush;
    private readonly INotificationRepository _notificationRepository;
    private readonly IPostRepository _postRepository;
    private readonly IPersonalFlagService _personalFlags;

    public LaboratoryService(
        ILaboratoryRepository repository,
        ILaboratoryReportFileStorage fileStorage,
        ILaboratoryFlagHashService flagHashService,
        IJwtService jwtService,
        INotificationPushService notificationPush,
        INotificationRepository notificationRepository,
        IPostRepository postRepository,
        IGroupRepository groups,
        ILaboratoryFlagVerifier flagVerifier,
        IFlagAttemptLimiter flagAttemptLimiter,
        IPersonalFlagService personalFlags)
    {
        _personalFlags = personalFlags;
        _flagVerifier = flagVerifier;
        _flagAttemptLimiter = flagAttemptLimiter;
        _groups = groups;
        _repository = repository;
        _fileStorage = fileStorage;
        _flagHashService = flagHashService;
        _jwtService = jwtService;
        _notificationPush = notificationPush;
        _notificationRepository = notificationRepository;
        _postRepository = postRepository;
    }

    /// <inheritdoc />
    public Task<PagedResultDto<GetLaboratoryListItemDto>> GetStudentLaboratoriesAsync(
        GetLaboratoryListRequest request,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();
        var normalizedRequest = NormalizePaging(request);
        var result = _repository.GetStudentLaboratoriesAsync(
            currentUser.UserId,
            normalizedRequest,
            cancellationToken);

        return result;
    }

    /// <inheritdoc />
    public async Task<GetLaboratoryDetailsResponse> GetStudentLaboratoryDetailsAsync(
        Guid laboratoryId,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();
        var laboratory = await _repository.GetStudentLaboratoryDetailsAsync(
            currentUser.UserId,
            laboratoryId,
            cancellationToken);

        if (laboratory is null)
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryNotFound,
                "Лабораторная работа не найдена");
        }

        var result = laboratory;

        if (laboratory.HasFlag)
        {
            // Экран восстанавливает счётчик и блокировку с сервера — после перезагрузки и на другом устройстве
            var window = _flagAttemptLimiter.CurrentWindow();
            var history = await _repository.GetFlagAttemptHistoryAsync(
                currentUser.UserId,
                laboratoryId,
                window,
                cancellationToken);

            result = laboratory with { FlagAttempts = _flagAttemptLimiter.Evaluate(history, window.NowUtc) };

            // Ключ стенда видит только сам студент; он детерминирован и в БД не хранится
            if (laboratory.FlagMode == LaboratoryFlagMode.Personal && _personalFlags.IsAvailable)
            {
                result = result with { StandKey = _personalFlags.StandKey(laboratoryId, currentUser.UserId) };
            }
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<OpenLaboratoryHintResponse> OpenHintAsync(
        Guid laboratoryId,
        Guid hintId,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();
        await EnsureLaboratoryAccessAsync(currentUser.UserId, laboratoryId, cancellationToken);
        var hint = await _repository.OpenHintAsync(
            currentUser.UserId,
            laboratoryId,
            hintId,
            cancellationToken);

        if (hint is null)
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryHintNotFound,
                "Подсказка не найдена");
        }

        var result = hint;

        return result;
    }

    /// <inheritdoc />
    public async Task<SubmitLaboratoryFlagResponse> SubmitFlagAsync(
        Guid laboratoryId,
        SubmitLaboratoryFlagRequest request,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();

        if (string.IsNullOrWhiteSpace(request.Flag))
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryFlagRequired, "Флаг обязателен");
        }

        if (request.Flag.Length > 500)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryFlagTooLong, "Флаг слишком длинный");
        }

        var details = await _repository.GetStudentLaboratoryDetailsAsync(
            currentUser.UserId,
            laboratoryId,
            cancellationToken);

        if (details is null)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryNotFound, "Лабораторная работа не найдена");
        }

        if (!details.HasFlag)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryFlagDisabled, "Для лабораторной работы не включена сдача флага");
        }

        var verification = await _flagVerifier.VerifyAsync(
            new FlagVerificationRequest(currentUser.UserId, laboratoryId, request.Flag) { Mode = details.FlagMode },
            cancellationToken);
        var isCorrect = verification.IsCorrect;
        var foreignFlagOwnerId = isCorrect ? null : verification.ForeignFlagOwnerId;
        var window = _flagAttemptLimiter.CurrentWindow();
        var attempt = new FlagAttemptRecord(
            _flagHashService.HashFlag(request.Flag),
            _flagHashService.MaskFlag(request.Flag),
            isCorrect,
            foreignFlagOwnerId);

        // Проверка лимита и запись попытки — один запрос под блокировкой пары «студент — работа»
        var recorded = await _repository.SubmitFlagAttemptAsync(
            currentUser.UserId,
            laboratoryId,
            attempt,
            window,
            cancellationToken);

        if (!recorded.Recorded)
        {
            CyberMetrics.FlagSubmitted(CyberMetrics.FlagResults.RateLimited);
            throw new FlagAttemptsExceededException(
                _flagAttemptLimiter.Evaluate(recorded.HistoryBefore, window.NowUtc));
        }

        if (foreignFlagOwnerId is { } ownerId)
        {
            await NotifyForeignFlagAsync(laboratoryId, currentUser.UserId, ownerId, cancellationToken);
        }

        CyberMetrics.FlagSubmitted(isCorrect ? CyberMetrics.FlagResults.Correct
            : foreignFlagOwnerId is null ? CyberMetrics.FlagResults.Incorrect : CyberMetrics.FlagResults.Foreign);

        // Для студента чужой флаг — обычная неверная попытка: ответ не раскрывает, что флаг чей-то
        var historyAfter = isCorrect
            ? recorded.HistoryBefore with { IsSolved = true }
            : recorded.HistoryBefore.WithFailedAttempt(window.NowUtc);
        var limit = _flagAttemptLimiter.Evaluate(historyAfter, window.NowUtc);

        var result = new SubmitLaboratoryFlagResponse
        {
            IsCorrect = isCorrect,
            Message = isCorrect ? "Флаг принят" : "Флаг неверный",
            EarnedPoints = isCorrect ? recorded.EarnedPoints : 0,
            Status = isCorrect
                ? nameof(LaboratoryReportStatus.Accepted)
                : nameof(StudentLaboratoryStatus.InProgress),
            RemainingAttempts = limit.RemainingAttempts,
            RetryAfterSeconds = limit.RetryAfterSeconds,
            UnlockAtUtc = limit.UnlockAtUtc
        };

        return result;
    }

    /// <inheritdoc />
    public async Task<UploadLaboratoryReportResponse> UploadReportAsync(
        Guid laboratoryId,
        UploadLaboratoryReportFileDto file,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();

        var labDetails = await _repository.GetStudentLaboratoryDetailsAsync(currentUser.UserId, laboratoryId, cancellationToken);
        if (labDetails is null)
            throw new LaboratoryException(ErrorCodes.LaboratoryNotFound, "Лабораторная работа не найдена");
        if (labDetails.DeadlineAtUtc.HasValue && DateTimeOffset.UtcNow > labDetails.DeadlineAtUtc.Value)
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryReportDeadlineExpired,
                "Срок сдачи отчёта по этой лабораторной истёк.");
        }

        await using var content = file.Content;

        // Состояние отчёта и файл проверяются до записи в хранилище; транзакция в репозитории повторяет проверку под блокировкой
        EnsureReportUploadAllowed(labDetails);
        UploadLaboratoryReportFileDto safeFile;
        try
        {
            safeFile = await ValidateReportFileAsync(file, cancellationToken);
        }
        catch (LaboratoryException)
        {
            CyberMetrics.ReportUploaded(accepted: false);
            throw;
        }

        var savedFile = await _fileStorage.SaveAsync(safeFile, cancellationToken);

        UploadLaboratoryReportResponse result;
        try
        {
            result = await _repository.UploadReportAsync(
                currentUser.UserId,
                laboratoryId,
                savedFile,
                cancellationToken);
        }
        catch
        {
            await DeleteUncommittedReportFileAsync(savedFile.StoragePath);
            throw;
        }

        CyberMetrics.ReportUploaded(accepted: true);

        var labTitle = await _repository.GetLaboratoryTitleAsync(laboratoryId, cancellationToken);
        var teacherIds = await _repository.GetTeacherIdsForStudentAsync(currentUser.UserId, cancellationToken);
        var nowUtc = DateTimeOffset.UtcNow;
        var notifTitle = "Загружен отчёт";
        var notifMessage = labTitle is not null
            ? $"Студент загрузил(а) отчёт по лабораторной «{labTitle}»"
            : "Студент загрузил(а) отчёт";

        foreach (var teacherId in teacherIds)
        {
            var notification = new NotificationModel(
                id: UUIDNext.Uuid.NewSequential(),
                userId: teacherId,
                calendarEventId: null,
                title: notifTitle,
                message: notifMessage,
                isRead: false,
                createdAtUtc: nowUtc);

            await _notificationRepository.CreateAsync(notification, cancellationToken);
            await _notificationPush.SendToUserAsync(
                teacherId,
                new NotificationMessageDto(notification.Id, notifTitle, notifMessage, nowUtc),
                cancellationToken);
        }

        return result;
    }

    /// <inheritdoc />
    public async Task<GetMyLaboratoryReportResponse> GetMyReportAsync(
        Guid laboratoryId,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();
        await EnsureLaboratoryAccessAsync(currentUser.UserId, laboratoryId, cancellationToken);
        var report = await _repository.GetMyReportAsync(
            currentUser.UserId,
            laboratoryId,
            cancellationToken);

        if (report is null)
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryReportNotFound,
                "Отчет не найден");
        }

        var result = report;

        return result;
    }

    /// <inheritdoc />
    public Task<GetMyProgressResponse> GetMyProgressAsync(CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();
        var result = _repository.GetMyProgressAsync(currentUser.UserId, cancellationToken);

        return result;
    }

    /// <inheritdoc />
    public Task<GetGroupLeaderboardResponse> GetGroupLeaderboardAsync(CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();
        return _repository.GetGroupLeaderboardAsync(currentUser.UserId, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<GetMyGradebookResponse> GetMyGradebookAsync(CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();
        var gradebook = await _repository.GetMyGradebookAsync(currentUser.UserId, cancellationToken);

        if (gradebook is null)
        {
            throw new LaboratoryException(
                ErrorCodes.GradebookNotFound,
                "Запись ведомости не найдена");
        }

        var result = gradebook;

        return result;
    }

    /// <inheritdoc />
    public Task<PagedResultDto<TeacherLaboratoryListItemDto>> GetTeacherLaboratoriesAsync(
        GetTeacherLaboratoryListRequest request,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();
        var normalizedRequest = NormalizePaging(request);
        var result = _repository.GetTeacherLaboratoriesAsync(
            normalizedRequest,
            currentUser.UserId,
            IsAdmin(currentUser),
            cancellationToken);

        return result;
    }

    /// <inheritdoc />
    public async Task<GetTeacherLaboratoryDetailsResponse> GetTeacherLaboratoryDetailsAsync(
        Guid laboratoryId,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();
        var laboratory = await _repository.GetTeacherLaboratoryDetailsAsync(
            laboratoryId,
            currentUser.UserId,
            IsAdmin(currentUser),
            cancellationToken);

        if (laboratory is null)
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryNotFound,
                "Лабораторная работа не найдена");
        }

        var result = laboratory;

        return result;
    }

    /// <inheritdoc />
    public async Task<CreateLaboratoryResponse> CreateLaboratoryAsync(
        CreateLaboratoryRequest request,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();

        await ValidateGroupsAsync(request.GroupIds, cancellationToken);
        var isPersonal = request.HasFlag && request.FlagMode == LaboratoryFlagMode.Personal;
        ValidateLaboratory(request, expectedFlagRequired: request.HasFlag && !isPersonal);
        var expectedFlagHash = request.HasFlag && !string.IsNullOrWhiteSpace(request.ExpectedFlag)
            ? _flagHashService.HashFlag(request.ExpectedFlag)
            : null;
        var id = UUIDNext.Uuid.NewSequential();
        await _repository.CreateLaboratoryAsync(
            id,
            request,
            expectedFlagHash,
            BuildFlagWrite(id, request),
            currentUser.UserId,
            cancellationToken);

        // При публикации: создаём пост в ленте новостей и рассылаем уведомления студентам
        if (request.IsPublished)
        {
            // Пост в ленте "Новости и объявления" (категория Лабораторные)
            var postContent = string.IsNullOrWhiteSpace(request.ShortDescription)
                ? $"Опубликована новая лабораторная работа «{request.Title}»."
                : request.ShortDescription;

            await _postRepository.CreatePostAsync(
                currentUser.UserId,
                new CreatePostRequest
                {
                    Title = request.Title,
                    Content = postContent,
                    Category = PostCategory.Laboratory,
                },
                cancellationToken);

            // Push-уведомления студентам
            var studentIds = await _repository.GetStudentIdsForLaboratoryAsync(id, currentUser.UserId, cancellationToken);
            var nowUtc = DateTimeOffset.UtcNow;
            var notifTitle = "Новое задание";
            var notifMessage = $"Добавлена новая лабораторная работа: «{request.Title}»";

            // Одна вставка на всех студентов работы вместо запроса на каждого
            var notifications = studentIds
                .Select(studentId => new NotificationModel(UUIDNext.Uuid.NewSequential(), studentId, null, notifTitle,
                    notifMessage, false, nowUtc))
                .ToList();
            if (notifications.Count > 0)
            {
                await _notificationRepository.CreateManyAsync(notifications, cancellationToken);
            }

            foreach (var notification in notifications)
            {
                await _notificationPush.SendToUserAsync(
                    notification.UserId,
                    new NotificationMessageDto(notification.Id, notifTitle, notifMessage, nowUtc),
                    cancellationToken);
            }
        }

        var result = new CreateLaboratoryResponse
        {
            Id = id
        };

        return result;
    }

    /// <inheritdoc />
    public async Task UpdateLaboratoryAsync(
        Guid laboratoryId,
        UpdateLaboratoryRequest request,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();

        await ValidateGroupsAsync(request.GroupIds, cancellationToken);
        ValidateLaboratory(request, expectedFlagRequired: false);
        var updateFlagHash = request.HasFlag && !string.IsNullOrWhiteSpace(request.ExpectedFlag);
        var expectedFlagHash = updateFlagHash ? _flagHashService.HashFlag(request.ExpectedFlag!) : null;

        var current = await _repository.GetTeacherFlagSettingsAsync(
            laboratoryId,
            currentUser.UserId,
            IsAdmin(currentUser),
            cancellationToken);

        if (current is null)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryNotFound, "Лабораторная работа не найдена");
        }

        // Переход с персонального флага на общий: без общего флага работу нельзя было бы сдать
        if (request.HasFlag
            && request.FlagMode == LaboratoryFlagMode.Static
            && current.Mode == LaboratoryFlagMode.Personal
            && !updateFlagHash
            && !current.HasExpectedFlag)
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryExpectedFlagRequired,
                "Флаг обязателен для лабораторной работы со сдачей флага");
        }

        await _repository.UpdateLaboratoryAsync(
            laboratoryId,
            request,
            expectedFlagHash,
            updateFlagHash,
            BuildFlagWrite(laboratoryId, request),
            currentUser.UserId,
            IsAdmin(currentUser),
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<LaboratoryFlagSecretResponse> GetFlagSecretAsync(
        Guid laboratoryId,
        CancellationToken cancellationToken)
    {
        var settings = await GetOwnPersonalFlagSettingsAsync(laboratoryId, cancellationToken);
        var result = new LaboratoryFlagSecretResponse
        {
            Secret = _personalFlags.UnprotectSecret(laboratoryId, settings.SecretProtected!),
            Template = settings.Template ?? PersonalFlagFormula.DefaultTemplate
        };

        return result;
    }

    /// <inheritdoc />
    public async Task<LaboratoryFlagSecretResponse> RegenerateFlagSecretAsync(
        Guid laboratoryId,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();
        var settings = await GetOwnPersonalFlagSettingsAsync(laboratoryId, cancellationToken);
        var secret = PersonalFlagFormula.NewSecret();
        var replaced = await _repository.ReplaceFlagSecretAsync(
            laboratoryId,
            currentUser.UserId,
            IsAdmin(currentUser),
            _personalFlags.ProtectSecret(laboratoryId, secret),
            cancellationToken);

        if (!replaced)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryNotFound, "Лабораторная работа не найдена");
        }

        var result = new LaboratoryFlagSecretResponse
        {
            Secret = secret,
            Template = settings.Template ?? PersonalFlagFormula.DefaultTemplate
        };

        return result;
    }

    /// <inheritdoc />
    public async Task<PagedResultDto<ForeignFlagAttemptDto>> GetForeignFlagAttemptsAsync(
        Guid laboratoryId,
        GetForeignFlagAttemptsRequest request,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();
        var normalized = request with
        {
            Page = Math.Max(1, request.Page),
            PageSize = Math.Clamp(request.PageSize, 1, 100)
        };
        var page = await _repository.GetForeignFlagAttemptsAsync(
            laboratoryId,
            currentUser.UserId,
            IsAdmin(currentUser),
            normalized,
            cancellationToken);

        if (page is null)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryNotFound, "Лабораторная работа не найдена");
        }

        return page;
    }

    /// <inheritdoc />
    public Task<PagedResultDto<TeacherReportListItemDto>> GetTeacherReportsAsync(
        GetTeacherReportListRequest request,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();
        var normalizedRequest = NormalizePaging(request);
        var result = _repository.GetTeacherReportsAsync(
            normalizedRequest,
            currentUser.UserId,
            IsAdmin(currentUser),
            cancellationToken);

        return result;
    }

    /// <inheritdoc />
    public Task<TeacherReportSummaryDto> GetTeacherReportSummaryAsync(
        GetTeacherReportSummaryRequest request,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();
        var result = _repository.GetTeacherReportSummaryAsync(
            request,
            currentUser.UserId,
            IsAdmin(currentUser),
            cancellationToken);

        return result;
    }

    /// <inheritdoc />
    public async Task<GetTeacherReportDetailsResponse> GetTeacherReportDetailsAsync(
        Guid reportId,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();
        var report = await _repository.GetTeacherReportDetailsAsync(
            reportId,
            currentUser.UserId,
            IsAdmin(currentUser),
            cancellationToken);

        if (report is null)
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryReportNotFound,
                "Отчет не найден");
        }

        var result = report;

        return result;
    }

    /// <inheritdoc />
    public async Task<LaboratoryReportFileDto> GetStudentReportFileAsync(
        Guid laboratoryId,
        Guid versionId,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();
        await EnsureLaboratoryAccessAsync(currentUser.UserId, laboratoryId, cancellationToken);
        var file = await _repository.GetStudentReportFileAsync(
            currentUser.UserId,
            laboratoryId,
            versionId,
            cancellationToken);

        if (file is null)
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryReportVersionNotFound,
                "Версия отчета не найдена");
        }

        return file;
    }

    /// <inheritdoc />
    public async Task<LaboratoryReportFileDto> GetReportFileAsync(
        Guid reportId,
        Guid versionId,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();
        var file = await _repository.GetReportFileAsync(
            reportId,
            versionId,
            currentUser.UserId,
            IsAdmin(currentUser),
            cancellationToken);

        if (file is null)
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryReportVersionNotFound,
                "Версия отчета не найдена");
        }

        var result = file;

        return result;
    }

    /// <inheritdoc />
    public async Task<ReviewLaboratoryReportResponse> ReviewReportAsync(
        Guid reportId,
        ReviewLaboratoryReportRequest request,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();

        if (request.Status is not LaboratoryReportStatus.Accepted
            and not LaboratoryReportStatus.RevisionRequired
            and not LaboratoryReportStatus.UnderReview)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryReviewInvalidStatus, "Некорректный статус проверки");
        }

        if (request.Status == LaboratoryReportStatus.Accepted && !request.Points.HasValue)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryReviewPointsRequired, "Баллы обязательны при принятии отчета");
        }

        if (request.Points is < 0)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryReviewPointsOutOfRange, "Баллы не могут быть отрицательными");
        }

        if (request.Status == LaboratoryReportStatus.RevisionRequired && string.IsNullOrWhiteSpace(request.Comment))
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryReviewCommentRequired, "Комментарий обязателен при отклонении отчета");
        }

        if (request.Comment?.Length > 4000)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryReviewCommentTooLong, "Комментарий слишком длинный");
        }

        var result = await _repository.ReviewReportAsync(
            currentUser.UserId,
            IsAdmin(currentUser),
            reportId,
            request,
            cancellationToken);

        // Уведомляем студента о результате проверки
        if (result.StudentId != Guid.Empty)
        {
            var nowUtc = DateTimeOffset.UtcNow;
            string notifTitle;
            string notifMessage;

            if (request.Status == LaboratoryReportStatus.Accepted)
            {
                notifTitle = "Отчёт принят";
                notifMessage = $"Ваш отчёт по лабораторной «{result.LaboratoryTitle}» принят! Получено {result.Points} баллов.";
            }
            else if (request.Status == LaboratoryReportStatus.RevisionRequired)
            {
                notifTitle = "Нужны правки";
                notifMessage = $"Преподаватель вернул отчёт по лабораторной «{result.LaboratoryTitle}» на доработку.";
            }
            else
            {
                notifTitle = "Отчёт на проверке";
                notifMessage = $"Ваш отчёт по лабораторной «{result.LaboratoryTitle}» взят на проверку.";
            }

            var notification = new NotificationModel(
                id: UUIDNext.Uuid.NewSequential(),
                userId: result.StudentId,
                calendarEventId: null,
                title: notifTitle,
                message: notifMessage,
                isRead: false,
                createdAtUtc: nowUtc);

            await _notificationRepository.CreateAsync(notification, cancellationToken);
            await _notificationPush.SendToUserAsync(
                result.StudentId,
                new NotificationMessageDto(notification.Id, notifTitle, notifMessage, nowUtc),
                cancellationToken);
        }

        return result;
    }

    /// <inheritdoc />
    public Task<PagedResultDto<TeacherGradebookItemDto>> GetTeacherGradebookAsync(
        GetTeacherGradebookRequest request,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();
        var normalizedRequest = NormalizePaging(request);
        var result = _repository.GetTeacherGradebookAsync(
            normalizedRequest,
            currentUser.UserId,
            IsAdmin(currentUser),
            cancellationToken);

        return result;
    }

    /// <inheritdoc />
    public Task<TeacherGradebookMatrixResponse> GetTeacherGradebookMatrixAsync(
        GetTeacherGradebookMatrixRequest request,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();
        var normalizedRequest = request with
        {
            Page = Math.Max(1, request.Page),
            PageSize = Math.Clamp(request.PageSize, 1, 100)
        };
        var result = _repository.GetTeacherGradebookMatrixAsync(
            normalizedRequest,
            currentUser.UserId,
            IsAdmin(currentUser),
            cancellationToken);

        return result;
    }

    /// <inheritdoc />
    public async Task<TeacherGradebookItemDto> UpdateGradebookAsync(
        Guid studentId,
        UpdateTeacherGradebookRequest request,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();

        if (request.LessonsAttended < 0 || request.TotalLessons < 0 || request.LessonsAttended > request.TotalLessons)
        {
            throw new LaboratoryException(ErrorCodes.GradebookAttendanceInvalid, "Число посещённых занятий не может превышать общее число занятий");
        }

        var result = await _repository.UpdateGradebookAsync(
            currentUser.UserId,
            studentId,
            request,
            IsAdmin(currentUser),
            cancellationToken);

        if (request.IsExamAllowed)
        {
            var nowUtc = DateTimeOffset.UtcNow;
            const string notifTitle = "Допуск к зачёту";
            const string notifMessage = "Поздравляем! Вы допущены к зачёту.";

            var notification = new NotificationModel(
                id: UUIDNext.Uuid.NewSequential(),
                userId: studentId,
                calendarEventId: null,
                title: notifTitle,
                message: notifMessage,
                isRead: false,
                createdAtUtc: nowUtc);

            await _notificationRepository.CreateAsync(notification, cancellationToken);
            await _notificationPush.SendToUserAsync(
                studentId,
                new NotificationMessageDto(notification.Id, notifTitle, notifMessage, nowUtc),
                cancellationToken);
        }

        return result;
    }

    /// <inheritdoc />
    public Task<IReadOnlyCollection<string>> GetDistinctBlocksAsync(CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();
        return _repository.GetDistinctBlocksAsync(currentUser.UserId, IsAdmin(currentUser), cancellationToken);
    }

    private LaboratoryFlagWrite BuildFlagWrite(Guid laboratoryId, CreateLaboratoryRequest request)
    {
        if (!request.HasFlag || request.FlagMode != LaboratoryFlagMode.Personal)
        {
            return LaboratoryFlagWrite.Static;
        }

        if (!_personalFlags.IsAvailable)
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryPersonalFlagsUnavailable,
                "Персональные флаги не настроены на сервере. Выберите общий флаг или обратитесь к администратору.");
        }

        // Секрет записывается, только если у работы его ещё нет: повторное сохранение не меняет флаги студентов
        var result = new LaboratoryFlagWrite(
            LaboratoryFlagMode.Personal,
            NormalizeFlagTemplate(request.FlagTemplate),
            _personalFlags.ProtectSecret(laboratoryId, PersonalFlagFormula.NewSecret()));

        return result;
    }

    private static string NormalizeFlagTemplate(string? template)
    {
        var result = string.IsNullOrWhiteSpace(template) ? PersonalFlagFormula.DefaultTemplate : template.Trim();

        return result;
    }

    private async Task<LaboratoryFlagSettings> GetOwnPersonalFlagSettingsAsync(
        Guid laboratoryId,
        CancellationToken cancellationToken)
    {
        var currentUser = GetCurrentUser();
        var settings = await _repository.GetTeacherFlagSettingsAsync(
            laboratoryId,
            currentUser.UserId,
            IsAdmin(currentUser),
            cancellationToken);

        if (settings is null)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryNotFound, "Лабораторная работа не найдена");
        }

        if (settings is not { HasFlag: true, Mode: LaboratoryFlagMode.Personal, SecretProtected: not null })
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryFlagSecretUnavailable,
                "У этой работы нет персонального флага");
        }

        return settings;
    }

    private async Task NotifyForeignFlagAsync(
        Guid laboratoryId,
        Guid studentId,
        Guid ownerId,
        CancellationToken cancellationToken)
    {
        var context = await _repository.GetForeignFlagNotificationContextAsync(
            laboratoryId,
            studentId,
            ownerId,
            cancellationToken);

        if (context?.TeacherId is not { } teacherId)
        {
            return;
        }

        var nowUtc = DateTimeOffset.UtcNow;
        const string notifTitle = "Сдан чужой флаг";
        var notifMessage = $"{context.StudentFullName} сдал(а) флаг студента {context.OwnerFullName} " +
                           $"по лабораторной «{context.LaboratoryTitle}». Попытка отклонена.";
        var notification = new NotificationModel(
            id: UUIDNext.Uuid.NewSequential(),
            userId: teacherId,
            calendarEventId: null,
            title: notifTitle,
            message: notifMessage,
            isRead: false,
            createdAtUtc: nowUtc);

        await _notificationRepository.CreateAsync(notification, cancellationToken);
        await _notificationPush.SendToUserAsync(
            teacherId,
            new NotificationMessageDto(notification.Id, notifTitle, notifMessage, nowUtc),
            cancellationToken);
    }

    private static void EnsureReportUploadAllowed(GetLaboratoryDetailsResponse labDetails)
    {
        if (labDetails.AllowReportUpload)
        {
            return;
        }

        throw labDetails.ReportStatus switch
        {
            LaboratoryReportStatus.Submitted or LaboratoryReportStatus.UnderReview => new LaboratoryException(
                ErrorCodes.LaboratoryReportPendingReview, "Предыдущая версия отчета ожидает проверки"),
            LaboratoryReportStatus.Accepted => new LaboratoryException(
                ErrorCodes.LaboratoryReportAcceptedFinal, "Принятый отчет нельзя отправить повторно"),
            _ => new LaboratoryException(
                ErrorCodes.LaboratoryReportResubmitForbidden, "Повторная отправка отчета запрещена")
        };
    }

    private static async Task<UploadLaboratoryReportFileDto> ValidateReportFileAsync(
        UploadLaboratoryReportFileDto file,
        CancellationToken cancellationToken)
    {
        if (file.Length <= 0)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryReportFileRequired, "Файл отчета обязателен");
        }

        if (file.Length > MaxReportFileSizeBytes)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryReportFileTooLarge, "Размер файла отчета не должен превышать 10 MB");
        }

        var fileName = SafeFileName.Normalize(file.FileName);
        var extension = Path.GetExtension(fileName);

        if (!AllowedReportExtensions.Contains(extension)
            || FileSignatures.ContentTypeFor(extension) is not { } contentType
            || !await FileSignatures.MatchesAsync(file.Content, extension, cancellationToken))
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryReportInvalidFileType, "Разрешены только PDF и DOCX файлы");
        }

        return file with { FileName = fileName, ContentType = contentType };
    }

    private async Task DeleteUncommittedReportFileAsync(string storagePath)
    {
        // Компенсация не должна подменять исходную ошибку; хранилище само пишет сбой удаления в журнал
        try
        {
            await _fileStorage.DeleteAsync(storagePath, CancellationToken.None);
        }
        catch (Exception)
        {
            // объект останется сиротой без ссылки из БД — выдать его нельзя
        }
    }

    /// <summary>
    /// Краткое описание видно в карточке списка работ; клиент держит тот же предел (SHORT_DESCRIPTION_MAX_LENGTH)
    /// </summary>
    public const int ShortDescriptionMaxLength = 300;

    private static void ValidateLaboratory(CreateLaboratoryRequest request, bool expectedFlagRequired)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryTitleRequired, "Название лабораторной работы обязательно");
        }

        if (request.Title.Length > 255)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryTitleTooLong, "Название лабораторной работы слишком длинное");
        }

        if (request.ShortDescription.Length > ShortDescriptionMaxLength)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryShortDescriptionTooLong,
                $"Краткое описание длиннее {ShortDescriptionMaxLength} символов");
        }

        if (string.IsNullOrWhiteSpace(request.Description))
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryDescriptionRequired, "Описание лабораторной работы обязательно");
        }

        if (!Enum.IsDefined(request.Difficulty))
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryDifficultyInvalid, "Некорректная сложность лабораторной работы");
        }

        if (string.IsNullOrWhiteSpace(request.Block))
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryBlockRequired, "Блок лабораторной работы обязателен");
        }

        if (request.Block.Trim().Length > 255)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryBlockTooLong, "Название блока слишком длинное");
        }

        if (request.MaxPoints <= 0)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryMaxPointsInvalid, "Максимальный балл должен быть больше 0");
        }

        if (!string.IsNullOrWhiteSpace(request.EnvironmentUrl)
            && !Uri.TryCreate(request.EnvironmentUrl, UriKind.Absolute, out _))
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryEnvironmentUrlInvalid, "Некорректная ссылка на окружение");
        }

        if (!Enum.IsDefined(request.FlagMode))
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryFlagModeInvalid, "Некорректный режим флага");
        }

        if (request.HasFlag
            && request.FlagMode == LaboratoryFlagMode.Personal
            && !PersonalFlagFormula.IsValidTemplate(NormalizeFlagTemplate(request.FlagTemplate)))
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryFlagTemplateInvalid,
                "Шаблон флага: от 2 до 100 символов, ровно один %s, латиница, цифры и _-{}[]():.@#!+=/");
        }

        if (expectedFlagRequired && string.IsNullOrWhiteSpace(request.ExpectedFlag))
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryExpectedFlagRequired, "Флаг обязателен для лабораторной работы со сдачей флага");
        }

        var duplicateHintOrderNumber = request.Hints
            .GroupBy(x => x.OrderNumber)
            .FirstOrDefault(x => x.Count() > 1);

        if (duplicateHintOrderNumber is not null)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryHintOrderDuplicate, "Номера подсказок должны быть уникальны");
        }

        foreach (var hint in request.Hints)
        {
            if (hint.OrderNumber <= 0)
            {
                throw new LaboratoryException(ErrorCodes.LaboratoryHintOrderInvalid, "Номер подсказки должен быть больше 0");
            }

            if (string.IsNullOrWhiteSpace(hint.Text))
            {
                throw new LaboratoryException(ErrorCodes.LaboratoryHintTextRequired, "Текст подсказки обязателен");
            }

            if (hint.PenaltyPoints < 0)
            {
                throw new LaboratoryException(ErrorCodes.LaboratoryHintPenaltyInvalid, "Штраф за подсказку не может быть отрицательным");
            }
        }
    }

    private static GetLaboratoryListRequest NormalizePaging(GetLaboratoryListRequest request)
    {
        var result = request with
        {
            Page = Math.Max(1, request.Page),
            PageSize = Math.Clamp(request.PageSize, 1, 100)
        };

        return result;
    }

    private async Task ValidateGroupsAsync(IReadOnlyCollection<Guid>? groupIds, CancellationToken cancellationToken)
    {
        if (groupIds is null || groupIds.Count == 0) return;
        var user = GetCurrentUser();
        var available = await _groups.GetTeacherGroupsAsync(user.UserId, IsAdmin(user), cancellationToken);
        var allowedIds = available.Select(g => g.Id).ToHashSet();
        if (groupIds.Any(id => !allowedIds.Contains(id)))
            throw new LaboratoryException(ErrorCodes.LaboratoryGroupsForbidden, "Можно выбрать только доступные вам группы");
    }

    private async Task EnsureLaboratoryAccessAsync(Guid studentId, Guid laboratoryId, CancellationToken cancellationToken)
    {
        if (!await _repository.CanAccessLaboratoryAsync(studentId, laboratoryId, cancellationToken))
            throw new LaboratoryException(ErrorCodes.LaboratoryNotFound, "Лабораторная работа не найдена");
    }

    private CurrentTokenUserDto GetCurrentUser()
    {
        var result = _jwtService.GetCurrentUser();

        return result;
    }

    private static bool IsAdmin(CurrentTokenUserDto currentUser)
    {
        var result = currentUser.Role is UserRole.Admin or UserRole.SuperAdmin;

        return result;
    }

    private static GetTeacherLaboratoryListRequest NormalizePaging(GetTeacherLaboratoryListRequest request)
    {
        var result = request with
        {
            Page = Math.Max(1, request.Page),
            PageSize = Math.Clamp(request.PageSize, 1, 100)
        };

        return result;
    }

    private static GetTeacherReportListRequest NormalizePaging(GetTeacherReportListRequest request)
    {
        var result = request with
        {
            Page = Math.Max(1, request.Page),
            PageSize = Math.Clamp(request.PageSize, 1, 100)
        };

        return result;
    }

    private static GetTeacherGradebookRequest NormalizePaging(GetTeacherGradebookRequest request)
    {
        var result = request with
        {
            Page = Math.Max(1, request.Page),
            PageSize = Math.Clamp(request.PageSize, 1, 100)
        };

        return result;
    }

    /// <summary>Сколько сроков календарь получает за раз: больше в окне не помещается на экран</summary>
    internal const int DeadlineLimit = 500;

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<LaboratoryDeadlineDto>> GetDeadlinesAsync(DateTimeOffset? from, DateTimeOffset? to,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var start = (from ?? now.AddDays(-62)).ToUniversalTime();
        var end = (to ?? now.AddDays(183)).ToUniversalTime();
        if (end <= start || end - start > Domain.Calendar.CalendarEventRange.MaxLength)
        {
            throw new BusinessException(ErrorCodes.CalendarRangeInvalid,
                "Укажите from и to: конец позже начала, окно не длиннее 400 дней");
        }

        var currentUser = GetCurrentUser();
        return await _repository.GetDeadlinesAsync(currentUser.UserId, currentUser.Role, start, end, DeadlineLimit,
            cancellationToken);
    }
}
