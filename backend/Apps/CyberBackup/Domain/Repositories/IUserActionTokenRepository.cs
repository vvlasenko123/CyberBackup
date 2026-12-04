using Domain.Auth;
using Domain.Mail;

namespace Domain.Repositories;

/// <summary>
/// Одноразовые токены сброса пароля и подтверждения адреса
/// </summary>
public interface IUserActionTokenRepository
{
    /// <summary>
    /// Одним оператором: найти активного пользователя с подтверждённым адресом, погасить его прежние токены сброса,
    /// записать новый и поставить письмо в очередь на адрес пользователя. Для неизвестного адреса выполняется тот же
    /// оператор без изменений — время ответа не выдаёт, есть ли учётная запись.
    /// </summary>
    /// <returns><c>true</c>, если письмо поставлено в очередь</returns>
    Task<bool> IssuePasswordResetAsync(string email, NewUserToken token, OutboxEmail mail, CancellationToken cancellationToken);

    /// <summary>
    /// Одним оператором: если адрес активного пользователя ещё не подтверждён, погасить прежние токены подтверждения,
    /// записать новый и поставить письмо в очередь
    /// </summary>
    /// <returns><c>true</c>, если письмо поставлено в очередь</returns>
    Task<bool> IssueEmailConfirmationAsync(Guid userId, NewUserToken token, OutboxEmail mail, CancellationToken cancellationToken);

    /// <summary>
    /// То же для многих пользователей одним оператором (массовый импорт): письма ставятся в очередь пачкой
    /// </summary>
    /// <returns>Сколько писем поставлено в очередь</returns>
    Task<int> IssueEmailConfirmationsAsync(IReadOnlyCollection<EmailConfirmationIssue> issues, CancellationToken cancellationToken);

    /// <summary>
    /// Проверить токен без погашения
    /// </summary>
    Task<UserTokenLookup> FindAsync(UserTokenPurpose purpose, string tokenHash, DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Одним оператором погасить действующий токен сброса и сменить пароль: из параллельных вызовов успешен один.
    /// Снимает требование сменить пароль при входе.
    /// </summary>
    /// <returns>Пользователь, чей пароль изменён, и его адрес, или <c>null</c></returns>
    Task<PasswordResetResult?> ResetPasswordAsync(string tokenHash, string passwordHash, DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Одним оператором погасить действующий токен подтверждения и отметить адрес подтверждённым
    /// </summary>
    /// <returns>Пользователь, чей адрес подтверждён, или <c>null</c></returns>
    Task<Guid?> ConfirmEmailAsync(string tokenHash, DateTimeOffset nowUtc, CancellationToken cancellationToken);
}
