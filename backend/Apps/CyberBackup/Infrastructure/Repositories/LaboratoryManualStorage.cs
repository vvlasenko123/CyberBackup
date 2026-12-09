using Application.Abstractions.Services.Laboratories.Contracts;
using Infrastucture.S3.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Infrastructure.Repositories;

/// <inheritdoc />
public sealed class LaboratoryManualStorage : ILaboratoryManualStorage
{
    private const string Prefix = "laboratory-manuals";

    private readonly MinioObjectStorage _storage;
    private readonly ILogger<LaboratoryManualStorage> _logger;

    public LaboratoryManualStorage(MinioObjectStorage storage, ILogger<LaboratoryManualStorage>? logger = null)
    {
        _storage = storage;
        _logger = logger ?? NullLogger<LaboratoryManualStorage>.Instance;
    }

    /// <inheritdoc />
    public async Task<string> SaveAsync(Stream content, long length, string extension, string contentType, CancellationToken cancellationToken)
    {
        // Имя объекта не зависит от имени файла пользователя
        var objectName = $"{Prefix}/{UUIDNext.Uuid.NewSequential():N}{extension}";
        await _storage.SaveAsync(objectName, content, length, contentType, cancellationToken);

        return objectName;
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
            _logger.LogWarning(ex, "Failed to remove laboratory manual object {StoragePath}", storagePath);
        }
    }
}
