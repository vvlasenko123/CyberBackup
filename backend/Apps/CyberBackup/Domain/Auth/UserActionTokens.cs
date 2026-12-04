namespace Domain.Auth;

/// <summary>
/// Назначение одноразового токена из письма
/// </summary>
public enum UserTokenPurpose : short
{
    PasswordReset = 1,
    EmailConfirmation = 2
}

/// <summary>
/// Состояние токена по ссылке
/// </summary>
public enum UserTokenStatus
{
    /// <summary>Токен действует</summary>
    Valid,

    /// <summary>Срок действия истёк</summary>
    Expired,

    /// <summary>Токен уже использован или погашен новым запросом</summary>
    Used,

    /// <summary>Токена нет, он другого назначения или учётная запись отключена</summary>
    Invalid
}

/// <summary>
/// Результат проверки токена
/// </summary>
public sealed record UserTokenLookup(UserTokenStatus Status, DateTimeOffset? ExpiresAtUtc)
{
    public static UserTokenLookup Invalid { get; } = new(UserTokenStatus.Invalid, null);
}

/// <summary>
/// Письмо подтверждения адреса для одного пользователя из пачки
/// </summary>
public sealed record EmailConfirmationIssue(Guid UserId, NewUserToken Token, Mail.OutboxEmail Mail);

/// <summary>
/// Пароль сменён по ссылке: чей и на какой адрес входит пользователь
/// </summary>
public sealed record PasswordResetResult(Guid UserId, string Email);

/// <summary>
/// Новый токен для записи в базу: только хэш, сам токен уходит в письмо
/// </summary>
public sealed record NewUserToken(Guid Id, string TokenHash, DateTimeOffset CreatedAtUtc, DateTimeOffset ExpiresAtUtc);
