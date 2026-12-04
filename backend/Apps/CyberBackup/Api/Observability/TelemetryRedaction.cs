using System.Text;
using System.Text.RegularExpressions;

namespace Api.Observability;

/// <summary>
/// CB-11: очистка текста, который приходит из браузера или из исключений, перед записью в журнал и трассы.
/// Убирает адреса почты, JWT, Bearer-токены и query string у ссылок, заменяет управляющие символы
/// (перевод строки в журнале позволил бы подделать соседнюю запись)
/// </summary>
public static partial class TelemetryRedaction
{
    /// <summary>Замена адреса почты</summary>
    public const string EmailReplacement = "[email]";

    /// <summary>Замена токена</summary>
    public const string TokenReplacement = "[REDACTED]";

    /// <summary>Очистить текст и обрезать до <paramref name="maxLength"/> символов</summary>
    public static string Clean(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        // Сначала ограничиваем объём работы регулярных выражений, потом чистим и обрезаем окончательно
        var bounded = text.Length > maxLength * 2 ? text[..(maxLength * 2)] : text;
        string redacted;
        try
        {
            redacted = Redact(bounded);
        }
        catch (RegexMatchTimeoutException)
        {
            return "[не удалось очистить текст]";
        }

        var single = ReplaceControlCharacters(redacted);
        return single.Length <= maxLength ? single : single[..maxLength] + "…";
    }

    /// <summary>Убрать ПДн и токены, сохранив переводы строк</summary>
    public static string Redact(string text)
    {
        var result = Jwt().Replace(text, TokenReplacement);
        result = Bearer().Replace(result, "Bearer " + TokenReplacement);
        result = UrlQuery().Replace(result, "${url}${pos}");
        result = Email().Replace(result, EmailReplacement);
        return result;
    }

    private static string ReplaceControlCharacters(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch is '\r')
            {
                continue;
            }

            builder.Append(ch switch
            {
                '\n' => " | ",
                _ when char.IsControl(ch) => " ",
                _ => ch.ToString()
            });
        }

        return builder.ToString();
    }

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex Email();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]*", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex Jwt();

    [GeneratedRegex(@"\bBearer\s+[A-Za-z0-9._~+/\-]+=*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex Bearer();

    // Ссылка (абсолютная или путь) с query string или хэшем: они убираются, позиция в файле (:строка:столбец) остаётся
    [GeneratedRegex(@"(?<url>(?:https?://[^\s?#""'()<>]+|/[^\s?#""'()<>]*))[?#][^\s""'()<>]*?(?<pos>:\d+:\d+)?(?=[\s""'()<>]|$)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex UrlQuery();
}
