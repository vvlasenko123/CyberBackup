using System.Text;
using System.Text.RegularExpressions;

namespace Application.Abstractions.Services.Forum;

/// <summary>
/// Ограничения и нормализация текста форума. Текст хранится как обычный текст (без HTML):
/// фронт выводит его как текст, переносы строк сохраняются
/// </summary>
public static partial class ForumTextRules
{
    public const int TitleMinLength = 3;
    public const int TitleMaxLength = 200;
    public const int BodyMaxLength = 5000;
    public const int SearchMaxLength = 100;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 50;

    /// <summary>
    /// Нормализует переводы строк, убирает управляющие символы (кроме перевода строки и табуляции) и обрезает края
    /// </summary>
    public static string Normalize(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var text = value.Replace("\r\n", "\n").Replace('\r', '\n');
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch == '\n' || ch == '\t' || !char.IsControl(ch))
            {
                builder.Append(ch);
            }
        }

        return builder.ToString().Trim();
    }

    /// <summary>
    /// Заголовок — одна строка: переводы строк и табуляции заменяются пробелом
    /// </summary>
    public static string NormalizeTitle(string? value) =>
        string.Join(' ', Normalize(value).Split(['\n', '\t', ' '], StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// Похоже ли на флаг вида <c>NEO{...}</c> или <c>flag{...}</c>: такой ответ всегда помечается спойлером,
    /// а в теме (её видят все) флаг публиковать нельзя
    /// </summary>
    public static bool LooksLikeFlag(string text) => FlagPattern().IsMatch(text);

    /// <summary>
    /// Шаблон ILIKE для поиска подстроки: %, _ и \ из ввода экранируются
    /// </summary>
    public static string? ToContainsPattern(string? search)
    {
        var term = NormalizeTitle(search);
        if (term.Length == 0)
        {
            return null;
        }

        var escaped = term.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
        return "%" + escaped + "%";
    }

    [GeneratedRegex(@"[A-Za-z0-9_]{2,20}\{[^{}\s]{3,200}\}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex FlagPattern();
}
