using System.Net;
using System.Net.Http.Headers;
using Infrastucture.S3.Options;
using Microsoft.Extensions.Options;
using Minio;
using Minio.DataModel.Args;

namespace Infrastucture.S3.Storage;

/// <summary>
/// Хранилище объектов в Minio
/// </summary>
public sealed class MinioObjectStorage
{
    private readonly IMinioClient _client;
    private readonly MinioOptions _options;

    // Хранилище — синглтон: проверка бакета нужна один раз, а не лишним запросом к MinIO на каждое чтение и запись
    private volatile bool _bucketReady;

    public MinioObjectStorage(
        IMinioClient client,
        IOptions<MinioOptions> options)
    {
        _client = client;
        _options = options.Value;
    }

    /// <summary>
    /// Сохранить объект в Minio
    /// </summary>
    public async Task SaveAsync(
        string objectName,
        Stream content,
        long objectSize,
        string contentType,
        CancellationToken cancellationToken)
    {
        await EnsureBucketExistsAsync(cancellationToken);

        if (content.CanSeek)
        {
            content.Position = 0;
        }

        var putObjectArgs = new PutObjectArgs()
            .WithBucket(_options.BucketName)
            .WithObject(objectName)
            .WithStreamData(content)
            .WithObjectSize(objectSize)
            .WithContentType(contentType);

        await _client.PutObjectAsync(putObjectArgs, cancellationToken);
    }

    /// <summary>
    /// Передать диапазон объекта из Minio непосредственно в целевой поток
    /// </summary>
    public async Task CopyToAsync(
        string objectName,
        Stream destination,
        long offset,
        long length,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        cancellationToken.ThrowIfCancellationRequested();
        if (length == 0)
            return;

        // SDK 7.0 перед ranged GetObject делает StatObject (HEAD) с тем же Range, а MinIO RELEASE.2025-10 отвечает на него
        // 206 — SDK считает это ошибкой (PartialContentException), и выдача любого файла падала с 500 (CB-4).
        // Поэтому диапазон читается одним GET по подписанной ссылке через HttpClient самого SDK, без HEAD.
        var url = await _client.PresignedGetObjectAsync(new PresignedGetObjectArgs()
            .WithBucket(_options.BucketName)
            .WithObject(objectName)
            .WithExpiry(PresignedReadExpirySeconds)).ConfigureAwait(false);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Range = new RangeHeaderValue(offset, offset + length - 1);
        using var response = await _client.Config.HttpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is not (HttpStatusCode.PartialContent or HttpStatusCode.OK))
            throw new IOException($"Хранилище вернуло {(int)response.StatusCode} при чтении объекта");

        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        // Если хранилище проигнорировало Range и отдало объект целиком, пропускаем начало
        if (response.StatusCode == HttpStatusCode.OK && offset > 0)
            await CopyExactlyAsync(body, Stream.Null, offset, cancellationToken).ConfigureAwait(false);
        await CopyExactlyAsync(body, destination, length, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Срок подписанной ссылки на чтение: она живёт только внутри одного запроса к API</summary>
    private const int PresignedReadExpirySeconds = 60;

    private static async Task CopyExactlyAsync(Stream source, Stream destination, long count, CancellationToken cancellationToken)
    {
        var buffer = new byte[64 * 1024];
        while (count > 0)
        {
            var read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, count)), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                throw new EndOfStreamException("Объект в хранилище короче ожидаемого");
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            count -= read;
        }
    }

    /// <summary>
    /// Прочитать небольшой объект целиком (аватар ≤ 1 МБ). Копирование асинхронное: синхронный
    /// <c>CopyTo</c> держал поток пула на всё время сетевого чтения из MinIO. Большие файлы отдаются
    /// потоком через <see cref="CopyToAsync"/>
    /// </summary>
    public async Task<Stream> OpenReadAsync(string objectName, CancellationToken cancellationToken)
    {
        await EnsureBucketExistsAsync(cancellationToken);

        var result = new MemoryStream();
        var args = new GetObjectArgs()
            .WithBucket(_options.BucketName)
            .WithObject(objectName)
            .WithCallbackStream((stream, ct) => stream.CopyToAsync(result, 64 * 1024, ct));

        await _client.GetObjectAsync(args, cancellationToken);
        result.Position = 0;
        return result;
    }
    
    public Task DeleteAsync(string objectName, CancellationToken cancellationToken)
        => _client.RemoveObjectAsync(new RemoveObjectArgs()
            .WithBucket(_options.BucketName).WithObject(objectName), cancellationToken);

    private async Task EnsureBucketExistsAsync(CancellationToken cancellationToken)
    {
        if (_bucketReady)
        {
            return;
        }

        var bucketExistsArgs = new BucketExistsArgs()
            .WithBucket(_options.BucketName);

        var exists = await _client.BucketExistsAsync(bucketExistsArgs, cancellationToken);

        if (!exists)
        {
            var makeBucketArgs = new MakeBucketArgs()
                .WithBucket(_options.BucketName);

            await _client.MakeBucketAsync(makeBucketArgs, cancellationToken);
        }

        _bucketReady = true;
    }
}
