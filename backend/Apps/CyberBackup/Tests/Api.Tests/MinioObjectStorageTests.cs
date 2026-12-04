using System.Reflection;
using Infrastucture.S3.Options;
using Infrastucture.S3.Storage;
using Microsoft.Extensions.Options;
using Minio;
using Minio.DataModel;
using Minio.DataModel.Args;
using Moq;
using Xunit;

namespace Api.Tests;

/// <summary>
/// Чтение объекта из MinIO без синхронного ввода-вывода (EXTRA-PERF) и одна проверка бакета на всё время жизни
/// </summary>
public sealed class MinioObjectStorageTests
{
    private readonly Mock<IMinioClient> _client = new();
    private readonly byte[] _content = Enumerable.Range(0, 300_000).Select(x => (byte)(x % 251)).ToArray();

    public MinioObjectStorageTests()
    {
        _client.Setup(x => x.BucketExistsAsync(It.IsAny<BucketExistsArgs>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _client.Setup(x => x.GetObjectAsync(It.IsAny<GetObjectArgs>(), It.IsAny<CancellationToken>()))
            .Returns(async (GetObjectArgs args, CancellationToken ct) =>
            {
                // Как и настоящий клиент, отдаём сетевой поток в колбэк; синхронное чтение из него запрещено
                var callback = AsyncCallback(args)
                               ?? throw new InvalidOperationException("Object is read with a synchronous callback");
                await callback(new AsyncOnlyStream(_content), ct);
                return null!;
            });
    }

    [Fact]
    public async Task Object_is_copied_asynchronously_and_bucket_is_checked_once()
    {
        var storage = new MinioObjectStorage(_client.Object,
            Options.Create(new MinioOptions { BucketName = "cyberbackup" }));

        await using var first = await storage.OpenReadAsync("avatars/a.webp", default);
        await using var second = await storage.OpenReadAsync("avatars/b.webp", default);

        Assert.Equal(0, first.Position);
        Assert.Equal(_content, ((MemoryStream)first).ToArray());
        Assert.Equal(_content.Length, second.Length);
        _client.Verify(x => x.BucketExistsAsync(It.IsAny<BucketExistsArgs>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    private static Func<Stream, CancellationToken, Task>? AsyncCallback(GetObjectArgs args) =>
        typeof(GetObjectArgs).GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(x => x.PropertyType == typeof(Func<Stream, CancellationToken, Task>))
            .Select(x => (Func<Stream, CancellationToken, Task>?)x.GetValue(args))
            .FirstOrDefault(x => x is not null);

    private sealed class AsyncOnlyStream(byte[] content) : Stream
    {
        private readonly MemoryStream _inner = new(content, writable: false);

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new InvalidOperationException("Synchronous read from a network stream");

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            new(_inner.Read(buffer.Span[..Math.Min(buffer.Length, 8192)]));

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
