using Infrastructure.Exceptions;
using Microsoft.Extensions.Logging;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Files;
using Application.Abstractions.Services.Laboratories;
using Application.Abstractions.Services.Questions.Contracts;
using Application.DTO.Calendar;
using Application.DTO.Laboratories;
using Application.DTO.Questions;
using Domain.Calendar;
using Domain.Repositories;
using Domain.User.Enums;

namespace Application.Abstractions.Services.Questions;

/// <inheritdoc />
public sealed class QuestionService : IQuestionService
{
    /// <summary>Лимиты вложений по макету (стр. 138): до 5 файлов по 10 МБ</summary>
    public const int MaxAttachments = 5;
    public const long MaxAttachmentBytes = 10 * 1024 * 1024;
    private const int MaxIdempotencyKeyLength = 64;

    private readonly ILogger<QuestionService> _logger;
    private readonly IQuestionAttachmentStorage _attachmentStorage;
    private readonly IQuestionRepository _repository;
    private readonly IJwtService _jwtService;
    private readonly INotificationPushService _notificationPush;
    private readonly INotificationRepository _notificationRepository;

    public QuestionService(
        IQuestionRepository repository,
        IQuestionAttachmentStorage attachmentStorage,
        ILogger<QuestionService> logger,
        IJwtService jwtService,
        INotificationPushService notificationPush,
        INotificationRepository notificationRepository)
    {
        _repository = repository;
        _attachmentStorage = attachmentStorage;
        _logger = logger;
        _jwtService = jwtService;
        _notificationPush = notificationPush;
        _notificationRepository = notificationRepository;
    }

    public Task<IReadOnlyCollection<QuestionListItemDto>> GetMyQuestionsAsync(CancellationToken ct)
    {
        var user = _jwtService.GetCurrentUser();
        return _repository.GetMyQuestionsAsync(user.UserId, ct);
    }

    public Task<Application.DTO.Laboratories.PagedResultDto<QuestionListItemDto>> GetMyQuestionsPageAsync(Application.DTO.PageQuery page, CancellationToken ct)
        => _repository.GetMyQuestionsPageAsync(_jwtService.GetCurrentUser().UserId, page, ct);

    public async Task<QuestionDetailDto> GetMyQuestionDetailAsync(Guid questionId, CancellationToken ct)
    {
        var user = _jwtService.GetCurrentUser();
        var detail = await _repository.GetQuestionDetailAsync(questionId, user.UserId, ct);
        if (detail is null) throw new QuestionException(ErrorCodes.QuestionNotFound, "Вопрос не найден");
        return detail;
    }

    public async Task<Guid> CreateQuestionAsync(CreateQuestionRequest request, CancellationToken ct)
    {
        if (request.LaboratoryTitle?.Length > 255 || request.Description.Length > 3000)
            throw new QuestionException(ErrorCodes.QuestionInvalid, "Тема должна содержать до 255 символов, описание — до 3000 символов");

        var user = _jwtService.GetCurrentUser();
        // Привязка по работе проверяется в том же SQL, что и вставка: чужая или скрытая работа — как несуществующая
        var created = await _repository.CreateQuestionAsync(user.UserId, request, ct)
                      ?? throw new LaboratoryException(ErrorCodes.LaboratoryNotFound, "Лабораторная работа не найдена");

        // Уведомляем всех преподавателей групп этого студента
        await NotifyTeachersAsync(
            studentId: user.UserId,
            title: "Новый вопрос",
            message: $"Студент задал новый вопрос{(created.LaboratoryTitle is not null ? $" по теме «{created.LaboratoryTitle}»" : "")}",
            ct);

        return created.Id;
    }

    public async Task CloseMyQuestionAsync(Guid questionId, CancellationToken ct)
    {
        var user = _jwtService.GetCurrentUser();
        var ok = await _repository.CloseQuestionAsync(questionId, user.UserId, ct);
        if (!ok) throw new QuestionException(ErrorCodes.QuestionNotFound, "Вопрос не найден");
    }

    public Task<PagedResultDto<TeacherQuestionListItemDto>> GetTeacherQuestionsAsync(
        GetTeacherQuestionsRequest request, CancellationToken ct)
    {
        var user = _jwtService.GetCurrentUser();
        var normalized = request with
        {
            Page = Math.Max(1, request.Page),
            PageSize = Math.Clamp(request.PageSize, 1, 100)
        };
        return _repository.GetTeacherQuestionsAsync(normalized, user.UserId, IsAdmin(user), ct);
    }

    public async Task<QuestionDetailDto> GetTeacherQuestionDetailAsync(Guid questionId, CancellationToken ct)
    {
        var user = _jwtService.GetCurrentUser();
        var detail = await _repository.GetQuestionDetailForTeacherAsync(questionId, user.UserId, IsAdmin(user), ct);
        if (detail is null) throw new QuestionException(ErrorCodes.QuestionNotFound, "Вопрос не найден");
        return detail;
    }

    public async Task ReplyToQuestionAsync(Guid questionId, ReplyToQuestionRequest request, CancellationToken ct, IReadOnlyList<UploadQuestionAttachmentDto>? files = null)
    {
        var user = _jwtService.GetCurrentUser();
        if (await IsReplayAsync(user.UserId, request.IdempotencyKey, ct)) return;
        request = await PrepareMessageAsync(questionId, request, files, ct);
        Guid studentId;
        try
        {
            var result = await _repository.ReplyToQuestionAsync(questionId, user.UserId, IsAdmin(user), request, ct);
            if (!await EnsureSavedAsync(result.Result, request)) return;
            studentId = result.StudentId;
        }
        catch
        {
            await DeleteAttachmentsAsync(request.Attachments);
            throw;
        }

        // Уведомляем студента об ответе и сохраняем в БД
        if (studentId != Guid.Empty)
        {
            var nowUtc = DateTimeOffset.UtcNow;
            const string title = "Ответ на вопрос";
            const string message = "Преподаватель ответил на ваш вопрос";
            var notification = new NotificationModel(
                id: UUIDNext.Uuid.NewSequential(),
                userId: studentId,
                calendarEventId: null,
                title: title,
                message: message,
                isRead: false,
                createdAtUtc: nowUtc);

            await _notificationRepository.CreateAsync(notification, ct);
            await _notificationPush.SendToUserAsync(
                studentId,
                new NotificationMessageDto(notification.Id, title, message, nowUtc),
                ct);
        }
    }

    public async Task SendStudentMessageAsync(Guid questionId, ReplyToQuestionRequest request, CancellationToken ct, IReadOnlyList<UploadQuestionAttachmentDto>? files = null)
    {
        var user = _jwtService.GetCurrentUser();
        if (await IsReplayAsync(user.UserId, request.IdempotencyKey, ct)) return;
        request = await PrepareMessageAsync(questionId, request, files, ct);
        try
        {
            var result = await _repository.SendStudentMessageAsync(questionId, user.UserId, request, ct);
            if (!await EnsureSavedAsync(result, request)) return;
        }
        catch
        {
            await DeleteAttachmentsAsync(request.Attachments);
            throw;
        }

        // Уведомляем преподавателей о новом сообщении студента
        await NotifyTeachersAsync(
            studentId: user.UserId,
            title: "Новое сообщение",
            message: "Студент написал новое сообщение в вопросе",
            ct);
    }

    /// <summary>
    /// Повтор уже принятой отправки (тот же Idempotency-Key автора) отвечает успехом без новой записи и без загрузки файлов
    /// </summary>
    private async Task<bool> IsReplayAsync(Guid authorId, string? idempotencyKey, CancellationToken ct)
    {
        if (idempotencyKey is null) return false;
        if (idempotencyKey.Length is 0 or > MaxIdempotencyKeyLength
            || !idempotencyKey.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'))
            throw new QuestionException(ErrorCodes.RequestIdempotencyKeyInvalid, "Некорректный заголовок Idempotency-Key");
        return await _repository.IsMessageRequestKnownAsync(authorId, idempotencyKey, ct);
    }

    /// <summary>
    /// true — сообщение записано. Повтор отправки: загруженные файлы не нужны, ответ — успех.
    /// Недоступный или закрытый вопрос — ошибка (вложения удалит вызывающий код).
    /// </summary>
    private async Task<bool> EnsureSavedAsync(QuestionMessageWriteResult result, ReplyToQuestionRequest request)
    {
        switch (result)
        {
            case QuestionMessageWriteResult.Saved:
                return true;
            case QuestionMessageWriteResult.Duplicate:
                await DeleteAttachmentsAsync(request.Attachments);
                return false;
            default:
                throw new QuestionException(ErrorCodes.QuestionNotFound, "Вопрос не найден или уже закрыт");
        }
    }

    public async Task CloseQuestionByTeacherAsync(Guid questionId, CancellationToken ct)
    {
        var user = _jwtService.GetCurrentUser();
        var ok = await _repository.CloseQuestionByTeacherAsync(questionId, user.UserId, IsAdmin(user), ct);
        if (!ok) throw new QuestionException(ErrorCodes.QuestionNotFound, "Вопрос не найден");
    }

    public Task<IReadOnlyCollection<string>> GetLaboratoryTitlesAsync(CancellationToken ct)
    {
        var user = _jwtService.GetCurrentUser();
        return _repository.GetLaboratoryTitlesAsync(user.UserId, IsAdmin(user), ct);
    }

    public async Task<QuestionAttachmentDownloadDto> DownloadAttachmentAsync(Guid questionId, Guid attachmentId, CancellationToken ct)
    {
        var detail = await GetAccessibleQuestionAsync(questionId, ct);
        var attachment = detail.Messages.SelectMany(m => m.Attachments).FirstOrDefault(a => a.Id == attachmentId)
            ?? throw new QuestionException(ErrorCodes.QuestionAttachmentNotFound, "Вложение не найдено");
        return new(attachment.StoragePath, attachment.FileName, attachment.ContentType, attachment.SizeBytes);
    }

    private Task<QuestionDetailDto> GetAccessibleQuestionAsync(Guid questionId, CancellationToken ct)
        => _jwtService.GetCurrentUser().Role == UserRole.Student
            ? GetMyQuestionDetailAsync(questionId, ct)
            : GetTeacherQuestionDetailAsync(questionId, ct);

    private async Task<ReplyToQuestionRequest> PrepareMessageAsync(Guid questionId, ReplyToQuestionRequest request,
        IReadOnlyList<UploadQuestionAttachmentDto>? files, CancellationToken ct)
    {
        files ??= [];
        var content = request.Content?.Trim() ?? string.Empty;
        if ((content.Length == 0 && files.Count == 0) || content.Length > 3000 || files.Count > MaxAttachments)
            throw new QuestionException(ErrorCodes.QuestionInvalidMessage, "Добавьте текст до 3000 символов или до 5 файлов");
        var detail = await GetAccessibleQuestionAsync(questionId, ct);
        if (detail.Status == Domain.Questions.Enums.QuestionStatus.Closed)
            throw new QuestionException(ErrorCodes.QuestionClosed, "Вопрос уже закрыт");

        var validated = new List<QuestionAttachmentDto>();
        foreach (var file in files)
        {
            var name = SafeFileName.Normalize(file.FileName);
            var ext = Path.GetExtension(name).ToLowerInvariant();
            var mime = FileSignatures.ContentTypeFor(ext)
                ?? throw new QuestionException(ErrorCodes.QuestionInvalidFile, "Допустимы JPG, PNG, GIF, PDF и DOCX");
            if (file.Length <= 0 || file.Length > MaxAttachmentBytes || !file.Content.CanSeek)
                throw new QuestionException(ErrorCodes.QuestionInvalidFile, "Файл должен быть непустым, до 10 МБ, имя — до 255 символов");
            if (!await FileSignatures.MatchesAsync(file.Content, ext, ct))
                throw new QuestionException(ErrorCodes.QuestionInvalidFile, "Содержимое файла не соответствует его формату");
            var id = UUIDNext.Uuid.NewSequential();
            validated.Add(new QuestionAttachmentDto { Id = id, FileName = name, ContentType = mime,
                SizeBytes = file.Length, StoragePath = $"question-attachments/{questionId:N}/{id:N}{ext}" });
        }
        var uploaded = new List<QuestionAttachmentDto>();
        try
        {
            for (var i = 0; i < validated.Count; i++)
            {
                var attachment = validated[i];
                uploaded.Add(attachment);
                await _attachmentStorage.SaveAsync(attachment.StoragePath, files[i].Content, files[i].Length, attachment.ContentType, ct);
            }
        }
        catch
        {
            await DeleteAttachmentsAsync(uploaded);
            throw;
        }
        return new ReplyToQuestionRequest { Content = content, Attachments = validated, IdempotencyKey = request.IdempotencyKey };
    }

    private async Task DeleteAttachmentsAsync(IEnumerable<QuestionAttachmentDto> attachments)
    {
        foreach (var attachment in attachments)
        {
            // Cleanup must not replace the original upload/database error.
            try { await _attachmentStorage.DeleteAsync(attachment.StoragePath, CancellationToken.None); }
            catch (Exception ex) { _logger.LogWarning(ex, "Failed to remove uncommitted question attachment {StoragePath}", attachment.StoragePath); }
        }
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    /// <summary>Отправить уведомление всем преподавателям групп студента и сохранить в БД</summary>
    private async Task NotifyTeachersAsync(Guid studentId, string title, string message, CancellationToken ct)
    {
        var teacherIds = await _repository.GetTeacherIdsForStudentAsync(studentId, ct);
        var now = DateTimeOffset.UtcNow;
        var notifications = teacherIds
            .Select(teacherId => new NotificationModel(UUIDNext.Uuid.NewSequential(), teacherId, null, title, message,
                false, now))
            .ToList();
        if (notifications.Count == 0) return;

        // Одна вставка на всех преподавателей, затем доставка уже сохранённых уведомлений
        await _notificationRepository.CreateManyAsync(notifications, ct);
        foreach (var notification in notifications)
        {
            await _notificationPush.SendToUserAsync(
                notification.UserId,
                new NotificationMessageDto(notification.Id, title, message, now),
                ct);
        }
    }

    private static bool IsAdmin(Application.DTO.Auth.CurrentTokenUserDto u) =>
        u.Role is UserRole.Admin or UserRole.SuperAdmin;
}
