using Domain.Auth;

namespace Application.Abstractions.UseCases.Auth.Contracts;

/// <summary>
/// Восстановление пароля по ссылке из письма
/// </summary>
public interface IPasswordRecoveryUseCaseManager
{
    /// <summary>
    /// Запросить письмо со ссылкой. Результат одинаков для любого адреса; лимиты по адресу и IP — 429
    /// </summary>
    Task RequestAsync(string email, string? clientIp, CancellationToken cancellationToken);

    /// <summary>
    /// Проверить ссылку перед показом формы
    /// </summary>
    Task<UserTokenLookup> ValidateAsync(string? token, string? clientIp, CancellationToken cancellationToken);

    /// <summary>
    /// Задать новый пароль по ссылке и завершить все сессии пользователя
    /// </summary>
    Task ResetAsync(string? token, string newPassword, string? clientIp, CancellationToken cancellationToken);
}

/// <summary>
/// Подтверждение адреса почты
/// </summary>
public interface IEmailConfirmationUseCaseManager
{
    /// <summary>
    /// Подтвердить адрес по ссылке из письма
    /// </summary>
    Task ConfirmAsync(string? token, string? clientIp, CancellationToken cancellationToken);

    /// <summary>
    /// Повторно отправить письмо текущему пользователю
    /// </summary>
    Task ResendAsync(CancellationToken cancellationToken);
}
