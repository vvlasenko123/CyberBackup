using System.ComponentModel.DataAnnotations;

namespace Api.Controllers.Models.Request;

/// <summary>
/// Запрос входа.
/// </summary>
public sealed record LoginRequest
{
    /// <summary>
    /// Почта.
    /// </summary>
    [Required(ErrorMessage = "Введите email")]
    [EmailAddress(ErrorMessage = "Email имеет некорректный формат")]
    public string Email { get; init; } = string.Empty;

    /// <summary>
    /// Пароль.
    /// </summary>
    [Required(ErrorMessage = "Введите пароль")]
    public string Password { get; init; } = string.Empty;
}