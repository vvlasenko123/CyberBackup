using Application.Abstractions.Services.Auth.Contracts;
using Application.Abstractions.Services.Files;
using Application.Abstractions.Services.Laboratories.Contracts;
using Application.DTO.Auth;
using Application.DTO.Laboratories;
using Domain.User.Enums;
using Infrastructure.Exceptions;

namespace Application.Abstractions.Services.Laboratories;

/// <inheritdoc />
public sealed class LaboratoryManualService : ILaboratoryManualService
{
    /// <summary>
    /// Методичка со скриншотами крупнее отчёта: до 20 МБ; клиент держит тот же предел (MANUAL_MAX_BYTES)
    /// </summary>
    public const long MaxFileSizeBytes = 20 * 1024 * 1024;

    // Те же форматы, что у отчёта: PDF открывается в браузере, DOCX — во встроенном просмотрщике
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase) { ".pdf", ".docx" };

    private readonly ILaboratoryManualRepository _repository;
    private readonly ILaboratoryManualStorage _storage;
    private readonly IJwtService _jwtService;

    public LaboratoryManualService(ILaboratoryManualRepository repository, ILaboratoryManualStorage storage, IJwtService jwtService)
    {
        _repository = repository;
        _storage = storage;
        _jwtService = jwtService;
    }

    /// <inheritdoc />
    public async Task<LaboratoryManualFileDto> GetForStudentAsync(Guid laboratoryId, CancellationToken cancellationToken)
    {
        var user = _jwtService.GetCurrentUser();
        var manual = await _repository.GetForStudentAsync(user.UserId, laboratoryId, cancellationToken);

        return manual ?? throw NotFound();
    }

    /// <inheritdoc />
    public async Task<LaboratoryManualFileDto> GetForTeacherAsync(Guid laboratoryId, CancellationToken cancellationToken)
    {
        var user = _jwtService.GetCurrentUser();
        var manual = await _repository.GetForTeacherAsync(laboratoryId, user.UserId, IsAdmin(user), cancellationToken);

        return manual ?? throw NotFound();
    }

    /// <inheritdoc />
    public async Task<LaboratoryManualDto> ReplaceAsync(Guid laboratoryId, UploadLaboratoryReportFileDto file, CancellationToken cancellationToken)
    {
        var user = _jwtService.GetCurrentUser();
        await using var content = file.Content;

        if (file.Length <= 0)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryManualFileRequired, "Выберите файл методички");
        }

        if (file.Length > MaxFileSizeBytes)
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryManualFileTooLarge, "Размер методички не должен превышать 20 МБ");
        }

        var fileName = SafeFileName.Normalize(file.FileName);
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (!AllowedExtensions.Contains(extension)
            || FileSignatures.ContentTypeFor(extension) is not { } contentType
            || !await FileSignatures.MatchesAsync(content, extension, cancellationToken))
        {
            throw new LaboratoryException(ErrorCodes.LaboratoryManualInvalidFileType, "Методичка — файл PDF или DOCX");
        }

        // Права и архив проверяются до записи в хранилище, чтобы чужая или архивная работа не оставляла объектов
        var editable = await _repository.CheckEditableAsync(laboratoryId, user.UserId, IsAdmin(user), cancellationToken);
        if (editable != LaboratoryManualChangeStatus.Changed)
        {
            throw ToException(editable);
        }

        var storagePath = await _storage.SaveAsync(content, file.Length, extension, contentType, cancellationToken);
        var write = new LaboratoryManualWrite(
            Id: UUIDNext.Uuid.NewSequential(),
            StoragePath: storagePath,
            FileName: fileName,
            ContentType: contentType,
            SizeBytes: file.Length,
            UploadedAtUtc: DateTimeOffset.UtcNow,
            UploadedBy: user.UserId);

        LaboratoryManualChangeResult result;
        try
        {
            result = await _repository.ReplaceAsync(laboratoryId, user.UserId, IsAdmin(user), write, cancellationToken);
        }
        catch
        {
            await _storage.DeleteAsync(storagePath, CancellationToken.None);
            throw;
        }

        if (result.Status != LaboratoryManualChangeStatus.Changed)
        {
            await _storage.DeleteAsync(storagePath, CancellationToken.None);
            throw ToException(result.Status);
        }

        await DeleteOrphanAsync(result.OrphanStoragePath);

        return new LaboratoryManualDto
        {
            Id = write.Id,
            FileName = write.FileName,
            ContentType = write.ContentType,
            SizeBytes = write.SizeBytes,
            UploadedAtUtc = write.UploadedAtUtc
        };
    }

    /// <inheritdoc />
    public async Task RemoveAsync(Guid laboratoryId, CancellationToken cancellationToken)
    {
        var user = _jwtService.GetCurrentUser();
        var result = await _repository.RemoveAsync(laboratoryId, user.UserId, IsAdmin(user), cancellationToken);
        if (result.Status != LaboratoryManualChangeStatus.Changed)
        {
            throw ToException(result.Status);
        }

        await DeleteOrphanAsync(result.OrphanStoragePath);
    }

    private async Task DeleteOrphanAsync(string? storagePath)
    {
        // Объект удаляется после фиксации в БД: копия работы, которая делит файл с оригиналом, его не теряет
        if (storagePath is not null)
        {
            await _storage.DeleteAsync(storagePath, CancellationToken.None);
        }
    }

    private static LaboratoryException ToException(LaboratoryManualChangeStatus status) => status switch
    {
        LaboratoryManualChangeStatus.Archived => new LaboratoryException(
            ErrorCodes.LaboratoryArchived, "Работа в архиве. Верните её из архива, чтобы изменить"),
        _ => new LaboratoryException(ErrorCodes.LaboratoryNotFound, "Лабораторная работа не найдена")
    };

    private static LaboratoryException NotFound()
        => new(ErrorCodes.LaboratoryManualNotFound, "Методичка не найдена");

    private static bool IsAdmin(CurrentTokenUserDto user) => user.Role is UserRole.Admin or UserRole.SuperAdmin;
}
