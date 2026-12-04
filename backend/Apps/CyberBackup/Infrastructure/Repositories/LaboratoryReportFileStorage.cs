using Application.Abstractions.Services.Laboratories.Contracts;
using Application.DTO.Laboratories;
using Infrastucture.S3.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Infrastructure.Repositories;

/// <inheritdoc />
public sealed class LaboratoryReportFileStorage : ILaboratoryReportFileStorage
{
    private const string ReportsPrefix = "laboratory-reports";

    private readonly MinioObjectStorage _storage;
    private readonly ILogger<LaboratoryReportFileStorage> _logger;

    public LaboratoryReportFileStorage(MinioObjectStorage storage, ILogger<LaboratoryReportFileStorage>? logger = null)
    {
        _storage = storage;
        _logger = logger ?? NullLogger<LaboratoryReportFileStorage>.Instance;
    }

    /// <inheritdoc />
    public async Task<SavedLaboratoryReportFileDto> SaveAsync(
        UploadLaboratoryReportFileDto file,
        CancellationToken cancellationToken)
    {
        var extension = Path.GetExtension(file.FileName);
        var objectName = $"{ReportsPrefix}/{UUIDNext.Uuid.NewSequential():N}{extension}";

        await _storage.SaveAsync(
            objectName,
            file.Content,
            file.Length,
            file.ContentType,
            cancellationToken);

        return new SavedLaboratoryReportFileDto(
            StoragePath: objectName,
            OriginalFileName: file.FileName,
            ContentType: file.ContentType,
            FileSizeBytes: file.Length);
    }

    /// <inheritdoc />
    public Task CopyToAsync(string storagePath, Stream destination, long offset, long length, CancellationToken cancellationToken)
        => _storage.CopyToAsync(storagePath, destination, offset, length, cancellationToken);

    /// <inheritdoc />
    public async Task DeleteAsync(string storagePath, CancellationToken cancellationToken)
    {
        try
        {
            await _storage.DeleteAsync(storagePath, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to remove uncommitted laboratory report object {StoragePath}", storagePath);
        }
    }
}
