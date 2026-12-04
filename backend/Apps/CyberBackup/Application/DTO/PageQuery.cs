namespace Application.DTO;

/// <summary>
/// Страница списка (EXTRA-PERF). Параметры необязательны: без <c>page</c> и <c>pageSize</c> маршрут отвечает прежним
/// массивом, с ними — <c>{ items, totalCount, page, pageSize }</c>. Размер страницы ограничен на сервере
/// </summary>
public sealed record PageQuery(int Page, int PageSize)
{
    /// <summary>Размер страницы по умолчанию</summary>
    public const int DefaultPageSize = 20;

    /// <summary>Наибольший размер страницы</summary>
    public const int MaxPageSize = 100;

    /// <summary>Наибольшая длина строки поиска</summary>
    public const int MaxSearchLength = 100;

    /// <summary>Сколько строк пропустить</summary>
    public int Offset => (Page - 1) * PageSize;

    /// <summary>
    /// Страница из параметров запроса, или <c>null</c>, если клиент их не передал (прежний ответ целиком)
    /// </summary>
    public static PageQuery? From(int? page, int? pageSize) => page is null && pageSize is null
        ? null
        : new PageQuery(Math.Clamp(page ?? 1, 1, 1_000_000), Math.Clamp(pageSize ?? DefaultPageSize, 1, MaxPageSize));

    /// <summary>
    /// Строка поиска без пробелов по краям и не длиннее предела; пустая — <c>null</c>
    /// </summary>
    public static string? Search(string? search)
    {
        var value = search?.Trim();
        return string.IsNullOrEmpty(value) ? null : value.Length > MaxSearchLength ? value[..MaxSearchLength] : value;
    }

    /// <summary>
    /// Шаблон LIKE для поиска подстроки: служебные символы <c>%</c>, <c>_</c> и <c>\</c> экранируются
    /// </summary>
    public static string? LikePattern(string? search) => search is null
        ? null
        : "%" + search.ToLowerInvariant().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
}
