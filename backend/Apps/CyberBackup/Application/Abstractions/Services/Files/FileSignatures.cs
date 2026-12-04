using System.IO.Compression;

namespace Application.Abstractions.Services.Files;

/// <summary>
/// Проверка типа загружаемого файла по содержимому (сигнатуре), а не по имени или Content-Type клиента.
/// Канонический MIME-тип берётся из таблицы, а не из запроса.
/// </summary>
public static class FileSignatures
{
    public const string Pdf = "application/pdf";
    public const string Docx = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    public const string Jpeg = "image/jpeg";
    public const string Png = "image/png";
    public const string Gif = "image/gif";

    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = Pdf,
        [".docx"] = Docx,
        [".jpg"] = Jpeg,
        [".jpeg"] = Jpeg,
        [".png"] = Png,
        [".gif"] = Gif
    };

    private static readonly byte[] PngHeader = [137, 80, 78, 71, 13, 10, 26, 10];

    /// <summary>
    /// Канонический MIME-тип для расширения или null, если расширение не поддерживается
    /// </summary>
    public static string? ContentTypeFor(string extension)
        => ContentTypes.GetValueOrDefault(extension);

    /// <summary>
    /// Совпадает ли содержимое с форматом, который обещает расширение.
    /// Поток должен поддерживать перемотку; после проверки позиция возвращается в начало.
    /// </summary>
    public static async Task<bool> MatchesAsync(Stream content, string extension, CancellationToken cancellationToken)
    {
        if (!content.CanSeek || ContentTypeFor(extension) is not { } contentType)
        {
            return false;
        }

        try
        {
            content.Position = 0;
            if (contentType == Docx)
            {
                return IsDocx(content);
            }

            var header = new byte[8];
            var count = await content.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken);
            var span = header.AsSpan(0, count);

            return contentType switch
            {
                Pdf => span.StartsWith("%PDF-"u8),
                Jpeg => span.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]),
                Png => span.StartsWith(PngHeader),
                Gif => span.StartsWith("GIF87a"u8) || span.StartsWith("GIF89a"u8),
                _ => false
            };
        }
        finally
        {
            content.Position = 0;
        }
    }

    // DOCX — ZIP-пакет OOXML с основным документом Word; другой ZIP (xlsx, архив) не подходит.
    // Читается только центральный каталог архива, распаковки нет.
    private static bool IsDocx(Stream content)
    {
        try
        {
            using var zip = new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);
            return zip.GetEntry("[Content_Types].xml") is not null && zip.GetEntry("word/document.xml") is not null;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }
}
