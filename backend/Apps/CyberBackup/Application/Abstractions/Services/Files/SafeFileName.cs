using System.Globalization;
using System.Text;

namespace Application.Abstractions.Services.Files;

/// <summary>
/// Безопасное отображаемое имя загруженного файла: без пути, управляющих и невидимых символов
/// (в том числе переворота текста U+202E), в форме NFC и не длиннее 255 символов с сохранением расширения.
/// Имя объекта в хранилище всегда генерируется отдельно и от этого имени не зависит.
/// </summary>
public static class SafeFileName
{
    public const int MaxLength = 255;
    private const int MaxExtensionLength = 16;
    private const string Fallback = "file";

    public static string Normalize(string? fileName)
    {
        var name = (fileName ?? string.Empty).Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        if (!name.IsNormalized(NormalizationForm.FormC))
        {
            name = name.Normalize(NormalizationForm.FormC);
        }

        var cleaned = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            if (IsAllowed(ch))
            {
                cleaned.Append(ch);
            }
        }

        name = cleaned.ToString().Trim();
        var dot = name.LastIndexOf('.');
        var extension = dot >= 0 && dot < name.Length - 1 ? name[dot..] : string.Empty;
        if (extension.Length > MaxExtensionLength || extension.Any(char.IsWhiteSpace))
        {
            extension = string.Empty;
        }

        var stem = (extension.Length > 0 ? name[..^extension.Length] : name).Trim().Trim('.').Trim();
        if (stem.Length == 0)
        {
            stem = Fallback;
        }

        var room = MaxLength - extension.Length;
        if (stem.Length > room)
        {
            stem = stem[..room];
            if (char.IsHighSurrogate(stem[^1]))
            {
                stem = stem[..^1];
            }
        }

        return stem + extension;
    }

    private static bool IsAllowed(char ch)
    {
        if (char.IsControl(ch) || ch is '<' or '>' or ':' or '"' or '|' or '?' or '*')
        {
            return false;
        }

        // Format (Cf): невидимые символы и управление направлением текста
        return CharUnicodeInfo.GetUnicodeCategory(ch) is not (UnicodeCategory.Format or UnicodeCategory.LineSeparator
            or UnicodeCategory.ParagraphSeparator);
    }
}
