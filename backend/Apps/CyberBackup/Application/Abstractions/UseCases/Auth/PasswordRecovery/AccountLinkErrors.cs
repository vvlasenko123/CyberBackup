using Domain.Auth;
using Infrastructure.Exceptions;

namespace Application.Abstractions.UseCases.Auth.PasswordRecovery;

/// <summary>
/// Ошибки ссылок из писем: клиент по коду показывает «Ссылка устарела» или «Ссылка недействительна»
/// </summary>
public static class AccountLinkErrors
{
    public static BusinessException For(UserTokenStatus status) => status switch
    {
        UserTokenStatus.Expired => new BusinessException(ErrorCodes.AuthLinkExpired,
            "Срок действия ссылки истёк. Запросите новую"),
        UserTokenStatus.Used => new BusinessException(ErrorCodes.AuthLinkUsed,
            "Ссылка уже использована. Запросите новую"),
        _ => new BusinessException(ErrorCodes.AuthLinkInvalid,
            "Ссылка недействительна. Запросите новую")
    };
}
