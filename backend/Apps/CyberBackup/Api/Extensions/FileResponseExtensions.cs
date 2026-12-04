using Api.Results;
using Application.Abstractions.Services.Files;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace Api.Extensions;

/// <summary>
/// Ответы с защищёнными файлами после проверки доступа к ресурсу.
/// </summary>
public static class FileResponseExtensions
{
    private static readonly HashSet<string> InlineContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "application/pdf",
        "image/jpeg",
        "image/png",
        "image/gif"
    };

    /// <summary>
    /// Отдать защищённый файл; поддерживаемые форматы можно открыть в браузере.
    /// Проверка прав выполняется до создания результата; чтение хранилища — при передаче тела.
    /// Если задан <paramref name="versionTag"/> (ID неизменяемой версии или вложения), ответ получает ETag
    /// и <c>private, no-cache</c>: браузер хранит копию, но сверяет её на каждом запросе, поэтому права проверяются всегда,
    /// а повторный просмотр той же версии отдаётся как 304 без чтения из хранилища. Без тега — <c>private, no-store</c>.
    /// Имя файла очищается (путь, управляющие символы) и передаётся в <c>filename</c> и <c>filename*</c> (RFC 5987).
    /// </summary>
    public static FileResult ProtectedFile(
        this ControllerBase controller,
        string contentType,
        string fileName,
        long fileLength,
        bool inline,
        Func<Stream, long, long, CancellationToken, Task> copyTo,
        Guid? versionTag = null)
    {
        var preview = inline && InlineContentTypes.Contains(contentType);
        var safeName = SafeFileName.Normalize(fileName);

        controller.Response.Headers.CacheControl = versionTag is null ? "private, no-store" : "private, no-cache";
        controller.Response.Headers["X-Content-Type-Options"] = "nosniff";

        if (preview)
        {
            var disposition = new ContentDispositionHeaderValue("inline");
            disposition.SetHttpFileName(safeName);
            controller.Response.Headers.ContentDisposition = disposition.ToString();
        }

        return new StorageFileResult(contentType, fileLength, copyTo)
        {
            FileDownloadName = preview ? string.Empty : safeName,
            EnableRangeProcessing = preview,
            EntityTag = versionTag is { } tag ? new EntityTagHeaderValue($"\"{tag:N}\"") : null
        };
    }
}
