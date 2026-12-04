using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Calendar.Contracts;
using Application.Abstractions.Services.Groups.Contracts;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.DTO.Auth;
using Application.DTO.Calendar;
using Application.DTO.Laboratories;
using Domain.Laboratories.Enums;
using Domain.User.Enums;
using Infrastructure.Exceptions;

namespace Application.Abstractions.Services.Laboratories;

/// <inheritdoc />
public sealed class LaboratoryLifecycleService : ILaboratoryLifecycleService
{
    /// <summary>
    /// Больше работ за одну операцию не копируется: запрос остаётся коротким, транзакция — небольшой
    /// </summary>
    public const int MaxBulkLaboratories = 100;

    /// <summary>
    /// Сдвиг срока — не больше десяти лет в любую сторону
    /// </summary>
    public const int MaxShiftDays = 3650;

    public const int MaxPeriodLabelLength = 50;
    public const int MaxTitleLength = 255;
    public const int MaxIdempotencyKeyLength = 64;

    /// <summary>
    /// Сколько хранится ответ операции для повтора с тем же ключом
    /// </summary>
    public static readonly TimeSpan IdempotencyWindow = TimeSpan.FromHours(24);

    private const string CopySuffix = "копия";
    private const int MaxNotificationMessageLength = 1000;

    private readonly ILaboratoryLifecycleRepository _repository;
    private readonly IGroupRepository _groups;
    private readonly IJwtService _jwtService;
    private readonly IPersonalFlagService _personalFlags;
    private readonly INotificationPushService _notificationPush;
    private readonly TimeProvider _time;

    public LaboratoryLifecycleService(
        ILaboratoryLifecycleRepository repository,
        IGroupRepository groups,
        IJwtService jwtService,
        IPersonalFlagService personalFlags,
        INotificationPushService notificationPush,
        TimeProvider time)
    {
        _repository = repository;
        _groups = groups;
        _jwtService = jwtService;
        _personalFlags = personalFlags;
        _notificationPush = notificationPush;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<CopyLaboratoryResponse> CopyAsync(
        Guid laboratoryId,
        CopyLaboratoryRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var user = _jwtService.GetCurrentUser();
        var key = NormalizeIdempotencyKey(idempotencyKey);
        ValidateSettings(request);
        var title = NormalizeTitle(request.Title);
        var requestHash = Hash(new
        {
            Kind = "single",
            LaboratoryId = laboratoryId,
            Title = title,
            Settings = Fingerprint(request)
        });

        if (await FindReplayAsync(user, key, requestHash, cancellationToken) is { } stored)
        {
            return ToSingle(stored);
        }

        await ValidateGroupsAsync(user, request.GroupIds, cancellationToken);
        var sources = await _repository.GetCopySourcesAsync(
            [laboratoryId], null, 1, user.UserId, IsAdmin(user), cancellationToken);
        var source = sources.FirstOrDefault()
                     ?? throw new LaboratoryException(ErrorCodes.LaboratoryNotFound, "Лабораторная работа не найдена");
        var nowUtc = _time.GetUtcNow();
        var item = BuildItem(source, request, title, nowUtc);
        var response = BuildResponse([(source, item, null)], request.Publish);
        var notification = request.Publish
            ? new LaboratoryCopyNotification(
                "Новое задание",
                Truncate($"Добавлена новая лабораторная работа: «{item.Title}»", MaxNotificationMessageLength))
            : null;
        var result = await CommitAsync(user, key, requestHash, nowUtc, [item], request, response, notification, cancellationToken);

        return ToSingle(result);
    }

    /// <inheritdoc />
    public async Task<BulkCopyLaboratoriesResponse> BulkCopyAsync(
        BulkCopyLaboratoriesRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var user = _jwtService.GetCurrentUser();
        var key = NormalizeIdempotencyKey(idempotencyKey);
        var (laboratoryIds, block) = NormalizeSelection(request);
        ValidateSettings(request);
        var requestHash = Hash(new
        {
            Kind = "bulk",
            LaboratoryIds = laboratoryIds?.Order().ToArray(),
            Block = block,
            Settings = Fingerprint(request)
        });

        if (await FindReplayAsync(user, key, requestHash, cancellationToken) is { } stored)
        {
            return stored;
        }

        await ValidateGroupsAsync(user, request.GroupIds, cancellationToken);
        var sources = await _repository.GetCopySourcesAsync(
            laboratoryIds, block, MaxBulkLaboratories, user.UserId, IsAdmin(user), cancellationToken);

        if (block is not null && sources.Count == 0)
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryCopySelectionInvalid,
                "В этом блоке нет ваших работ. Выберите другой блок");
        }

        var nowUtc = _time.GetUtcNow();
        var outcomes = new List<(LaboratoryCopySource Source, LaboratoryCopyPlanItem? Item, LaboratoryException? Error)>();

        foreach (var source in sources)
        {
            try
            {
                outcomes.Add((source, BuildItem(source, request, null, nowUtc), null));
            }
            catch (LaboratoryException error)
            {
                outcomes.Add((source, null, error));
            }
        }

        // Работы из списка, которых нет или которые чужие, — отдельной строкой отчёта, без подробностей
        foreach (var missingId in laboratoryIds?.Where(id => sources.All(x => x.Id != id)) ?? [])
        {
            outcomes.Add((
                new LaboratoryCopySource { Id = missingId },
                null,
                new LaboratoryException(ErrorCodes.LaboratoryNotFound, "Лабораторная работа не найдена")));
        }

        var response = BuildResponse(outcomes, request.Publish);
        var items = outcomes.Where(x => x.Item is not null).Select(x => x.Item!).ToList();

        if (items.Count == 0)
        {
            return response;
        }

        var notification = request.Publish
            ? new LaboratoryCopyNotification("Новые задания", $"Добавлено лабораторных работ: {items.Count}")
            : null;

        return await CommitAsync(user, key, requestHash, nowUtc, items, request, response, notification, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<LaboratoryArchiveResponse> ArchiveAsync(Guid laboratoryId, CancellationToken cancellationToken)
    {
        var user = _jwtService.GetCurrentUser();
        var archivedAt = await _repository.ArchiveAsync(
            laboratoryId, user.UserId, IsAdmin(user), _time.GetUtcNow(), cancellationToken)
            ?? throw new LaboratoryException(ErrorCodes.LaboratoryNotFound, "Лабораторная работа не найдена");

        return new LaboratoryArchiveResponse { Id = laboratoryId, IsArchived = true, ArchivedAtUtc = archivedAt };
    }

    /// <inheritdoc />
    public async Task<LaboratoryArchiveResponse> UnarchiveAsync(Guid laboratoryId, CancellationToken cancellationToken)
    {
        var user = _jwtService.GetCurrentUser();

        if (!await _repository.UnarchiveAsync(laboratoryId, user.UserId, IsAdmin(user), _time.GetUtcNow(), cancellationToken))
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryNotFound, "Лабораторная работа не найдена");
        }

        return new LaboratoryArchiveResponse { Id = laboratoryId, IsArchived = false };
    }

    /// <inheritdoc />
    public async Task<DeleteLaboratoryResponse> DeleteAsync(Guid laboratoryId, CancellationToken cancellationToken)
    {
        var user = _jwtService.GetCurrentUser();
        var removed = await _repository.DeleteOrArchiveAsync(
            laboratoryId, user.UserId, IsAdmin(user), _time.GetUtcNow(), cancellationToken);

        var result = removed.Outcome switch
        {
            LaboratoryRemoveOutcome.Deleted => new DeleteLaboratoryResponse { Result = DeleteLaboratoryResponse.Deleted },
            LaboratoryRemoveOutcome.Archived => new DeleteLaboratoryResponse
            {
                Result = DeleteLaboratoryResponse.Archived,
                ArchivedAtUtc = removed.ArchivedAtUtc
            },
            _ => throw new LaboratoryException(ErrorCodes.LaboratoryNotFound, "Лабораторная работа не найдена")
        };

        return result;
    }

    private async Task<BulkCopyLaboratoriesResponse> CommitAsync(
        CurrentTokenUserDto user,
        string? key,
        string requestHash,
        DateTimeOffset nowUtc,
        IReadOnlyCollection<LaboratoryCopyPlanItem> items,
        LaboratoryCopySettings settings,
        BulkCopyLaboratoriesResponse response,
        LaboratoryCopyNotification? notification,
        CancellationToken cancellationToken)
    {
        var plan = new LaboratoryCopyPlan
        {
            UserId = user.UserId,
            FallbackAuthorId = user.UserId,
            Items = items,
            GroupIds = settings.GroupIds?.Distinct().ToArray() ?? [],
            Publish = settings.Publish,
            NowUtc = nowUtc,
            IdempotencyKey = key,
            RequestHash = requestHash,
            ResponseJson = JsonSerializer.Serialize(response),
            Notification = notification
        };
        var committed = await _repository.CommitCopyAsync(plan, nowUtc - IdempotencyWindow, cancellationToken);

        if (committed.Replay is { } replay)
        {
            // Параллельный повтор с тем же ключом успел первым: отдаём его результат
            return FromReplay(replay, requestHash);
        }

        if (notification is not null)
        {
            await PushAsync(committed.Recipients, notification, nowUtc, cancellationToken);
        }

        return response;
    }

    private async Task PushAsync(
        IReadOnlyCollection<LaboratoryCopyNotificationRecipient> recipients,
        LaboratoryCopyNotification notification,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        foreach (var recipient in recipients)
        {
            try
            {
                await _notificationPush.SendToUserAsync(
                    recipient.UserId,
                    new NotificationMessageDto(recipient.NotificationId, notification.Title, notification.Message, nowUtc),
                    cancellationToken);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // Копии и уведомления уже записаны; студент увидит уведомление в истории после переподключения
            }
        }
    }

    private async Task<BulkCopyLaboratoriesResponse?> FindReplayAsync(
        CurrentTokenUserDto user,
        string? key,
        string requestHash,
        CancellationToken cancellationToken)
    {
        if (key is null)
        {
            return null;
        }

        var replay = await _repository.FindCopyOperationAsync(
            user.UserId, key, _time.GetUtcNow() - IdempotencyWindow, cancellationToken);

        return replay is null ? null : FromReplay(replay, requestHash);
    }

    private static BulkCopyLaboratoriesResponse FromReplay(LaboratoryCopyReplay replay, string requestHash)
    {
        if (!string.Equals(replay.RequestHash.Trim(), requestHash, StringComparison.Ordinal))
        {
            throw new LaboratoryException(
                ErrorCodes.RequestIdempotencyKeyReused,
                "Этот ключ повтора уже использован для другого копирования. Обновите страницу и повторите");
        }

        var result = JsonSerializer.Deserialize<BulkCopyLaboratoriesResponse>(replay.ResponseJson)
                     ?? throw new InvalidOperationException("Stored copy response is empty");

        return result;
    }

    private static CopyLaboratoryResponse ToSingle(BulkCopyLaboratoriesResponse response)
    {
        var item = response.Items.Single();

        return new CopyLaboratoryResponse
        {
            Id = item.LaboratoryId!.Value,
            SourceLaboratoryId = item.SourceLaboratoryId,
            Title = item.Title ?? string.Empty,
            IsPublished = response.IsPublished,
            DeadlineAtUtc = item.DeadlineAtUtc
        };
    }

    private static BulkCopyLaboratoriesResponse BuildResponse(
        IReadOnlyCollection<(LaboratoryCopySource Source, LaboratoryCopyPlanItem? Item, LaboratoryException? Error)> outcomes,
        bool publish)
    {
        var items = outcomes
            .Select(x => new LaboratoryCopyItemDto
            {
                SourceLaboratoryId = x.Source.Id,
                SourceTitle = x.Error?.Code == ErrorCodes.LaboratoryNotFound ? null : x.Source.Title,
                IsCopied = x.Item is not null,
                LaboratoryId = x.Item?.NewId,
                Title = x.Item?.Title,
                DeadlineAtUtc = x.Item?.DeadlineAtUtc,
                ErrorCode = x.Error?.Code,
                ErrorMessage = x.Error?.Message
            })
            .ToList();

        return new BulkCopyLaboratoriesResponse
        {
            Copied = items.Count(x => x.IsCopied),
            Failed = items.Count(x => !x.IsCopied),
            IsPublished = publish,
            Items = items
        };
    }

    /// <summary>
    /// Копия одной работы: название, срок и секрет флага. Всё остальное копируется из источника в SQL
    /// </summary>
    private LaboratoryCopyPlanItem BuildItem(
        LaboratoryCopySource source,
        LaboratoryCopySettings settings,
        string? title,
        DateTimeOffset nowUtc)
    {
        var newId = UUIDNext.Uuid.NewSequential();
        var deadline = settings.DeadlineAtUtc?.ToUniversalTime()
                       ?? (settings.ShiftDays is { } days ? source.DeadlineAtUtc?.AddDays(days) : null);

        if (deadline is not null && deadline <= nowUtc)
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryCopyDeadlinePast,
                "Новый срок уже прошёл. Укажите дату в будущем или больший сдвиг");
        }

        var result = new LaboratoryCopyPlanItem(
            source.Id,
            newId,
            title ?? CopyTitle(source.Title, settings.PeriodLabel),
            deadline,
            CopyFlagSecret(source, newId, settings.FlagSecret));

        return result;
    }

    /// <summary>
    /// Секрет персонального флага копии: новый по умолчанию, чтобы флаги прошлого периода не подходили,
    /// или тот же, перешифрованный под новую работу (шифр привязан к id работы)
    /// </summary>
    private string? CopyFlagSecret(LaboratoryCopySource source, Guid newId, LaboratoryCopyFlagSecret mode)
    {
        if (!source.HasFlag || source.FlagMode != LaboratoryFlagMode.Personal)
        {
            return null;
        }

        if (!_personalFlags.IsAvailable)
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryPersonalFlagsUnavailable,
                "Персональные флаги не настроены на сервере. Обратитесь к администратору.");
        }

        var secret = mode == LaboratoryCopyFlagSecret.Keep && source.FlagSecretProtected is { } stored
            ? _personalFlags.UnprotectSecret(source.Id, stored)
            : PersonalFlagFormula.NewSecret();
        var result = _personalFlags.ProtectSecret(newId, secret);

        return result;
    }

    private static string CopyTitle(string title, string? periodLabel)
    {
        var suffix = $" ({(string.IsNullOrWhiteSpace(periodLabel) ? CopySuffix : periodLabel.Trim())})";
        var baseTitle = title.Trim();

        if (baseTitle.Length + suffix.Length > MaxTitleLength)
        {
            baseTitle = baseTitle[..(MaxTitleLength - suffix.Length)].TrimEnd();
        }

        return baseTitle + suffix;
    }

    private static string? NormalizeTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var result = title.Trim();

        if (result.Length > MaxTitleLength)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryTitleTooLong, "Название лабораторной работы слишком длинное");
        }

        return result;
    }

    private static void ValidateSettings(LaboratoryCopySettings settings)
    {
        if (settings.DeadlineAtUtc is not null && settings.ShiftDays is not null)
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryCopyDeadlineConflict,
                "Укажите либо новый срок, либо сдвиг в днях");
        }

        if (settings.ShiftDays is { } days && (days == 0 || Math.Abs(days) > MaxShiftDays))
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryCopyShiftInvalid,
                $"Сдвиг срока — от 1 до {MaxShiftDays} дней");
        }

        if (settings.PeriodLabel is { } label && label.Trim().Length > MaxPeriodLabelLength)
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryCopyPeriodLabelInvalid,
                $"Подпись периода — до {MaxPeriodLabelLength} символов");
        }

        if (!Enum.IsDefined(settings.FlagSecret))
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryCopyFlagSecretInvalid,
                "Выберите, что сделать с секретом флага: новый или тот же");
        }
    }

    private static (IReadOnlyCollection<Guid>? Ids, string? Block) NormalizeSelection(BulkCopyLaboratoriesRequest request)
    {
        var ids = request.LaboratoryIds?.Where(id => id != Guid.Empty).Distinct().ToArray();
        var block = string.IsNullOrWhiteSpace(request.Block) ? null : request.Block.Trim();
        var hasIds = ids is { Length: > 0 };

        if (hasIds == (block is not null))
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryCopySelectionInvalid,
                "Выберите работы списком или укажите блок");
        }

        if (ids is { Length: > MaxBulkLaboratories } || block is { Length: > MaxTitleLength })
        {
            throw new LaboratoryException(
                ErrorCodes.LaboratoryCopySelectionInvalid,
                $"За один раз можно скопировать не больше {MaxBulkLaboratories} работ");
        }

        return (hasIds ? ids : null, block);
    }

    private static string? NormalizeIdempotencyKey(string? key)
    {
        if (key is null)
        {
            return null;
        }

        if (key.Length is 0 or > MaxIdempotencyKeyLength
            || !key.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'))
        {
            throw new LaboratoryException(
                ErrorCodes.RequestIdempotencyKeyInvalid,
                "Некорректный заголовок Idempotency-Key");
        }

        return key;
    }

    private static object Fingerprint(LaboratoryCopySettings settings) => new
    {
        GroupIds = settings.GroupIds?.Distinct().Order().ToArray() ?? [],
        DeadlineAtUtc = settings.DeadlineAtUtc?.ToUniversalTime(),
        settings.ShiftDays,
        PeriodLabel = settings.PeriodLabel?.Trim(),
        settings.Publish,
        settings.FlagSecret
    };

    private static string Hash(object value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value)));
        var result = Convert.ToHexStringLower(bytes);

        return result;
    }

    private static string Truncate(string value, int maxLength)
        => value.Length <= maxLength ? value : value[..(maxLength - 1)] + "…";

    private async Task ValidateGroupsAsync(
        CurrentTokenUserDto user,
        IReadOnlyCollection<Guid>? groupIds,
        CancellationToken cancellationToken)
    {
        if (groupIds is null || groupIds.Count == 0)
        {
            return;
        }

        var available = await _groups.GetTeacherGroupsAsync(user.UserId, IsAdmin(user), cancellationToken);
        var allowedIds = available.Select(g => g.Id).ToHashSet();

        if (groupIds.Any(id => !allowedIds.Contains(id)))
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryGroupsForbidden, "Можно выбрать только доступные вам группы");
        }
    }

    private static bool IsAdmin(CurrentTokenUserDto user) => user.Role is UserRole.Admin or UserRole.SuperAdmin;
}
