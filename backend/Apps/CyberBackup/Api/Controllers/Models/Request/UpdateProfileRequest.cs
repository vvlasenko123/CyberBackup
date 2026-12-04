using System.ComponentModel.DataAnnotations;

namespace Api.Controllers.Models.Request;

/// <summary>
/// Запрос на замену контактов и текста «О себе» в собственном профиле. null или пустая строка очищают значение
/// </summary>
public sealed record UpdateProfileRequest
{
    /// <summary>
    /// Телефон: 10-15 цифр, допустимы пробелы, дефисы, скобки и ведущий +
    /// </summary>
    [MaxLength(200, ErrorMessage = "Слишком длинное значение")]
    public string? Phone { get; init; }

    /// <summary>
    /// Telegram: имя пользователя, допускаются @ и ссылка t.me
    /// </summary>
    [MaxLength(200, ErrorMessage = "Слишком длинное значение")]
    public string? Telegram { get; init; }

    /// <summary>
    /// VK: короткое имя или идентификатор страницы, допускается ссылка vk.com
    /// </summary>
    [MaxLength(200, ErrorMessage = "Слишком длинное значение")]
    public string? Vk { get; init; }

    /// <summary>
    /// О себе: до 300 символов после обрезки пробелов. Верхняя граница входа защищает от больших тел,
    /// точную длину проверяет сервис и отвечает кодом profile.about_too_long
    /// </summary>
    [MaxLength(2000, ErrorMessage = "Слишком длинный текст")]
    public string? About { get; init; }
}
