using System.ComponentModel.DataAnnotations;

namespace Api.Controllers.Models.Request;

/// <summary>
/// Запрос письма для восстановления пароля
/// </summary>
public sealed record ForgotPasswordRequest
{
    /// <summary>
    /// Почта
    /// </summary>
    [Required]
    [EmailAddress]
    [MaxLength(255)]
    public string Email { get; init; } = string.Empty;
}

/// <summary>
/// Новый пароль по ссылке из письма
/// </summary>
public sealed record ResetPasswordRequest
{
    /// <summary>
    /// Токен из ссылки
    /// </summary>
    [Required]
    [MaxLength(64)]
    public string Token { get; init; } = string.Empty;

    /// <summary>
    /// Новый пароль; политика (от 8 до 128 символов) проверяется в сценарии, чтобы вернуть понятное сообщение
    /// </summary>
    [Required]
    [MaxLength(1024)]
    public string NewPassword { get; init; } = string.Empty;
}

/// <summary>
/// Подтверждение адреса по ссылке из письма
/// </summary>
public sealed record ConfirmEmailRequest
{
    /// <summary>
    /// Токен из ссылки
    /// </summary>
    [Required]
    [MaxLength(64)]
    public string Token { get; init; } = string.Empty;
}
