namespace Domain.Mail;

/// <summary>
/// Письмо для постановки в очередь. Адрес получателя подставляется из базы или передаётся отдельно.
/// </summary>
/// <param name="Kind">Тип письма для журналов и метрик (password_reset, email_confirmation)</param>
/// <param name="ExpiresAtUtc">После этого момента письмо бесполезно (ссылка истекла) и не отправляется</param>
public sealed record OutboxEmail(
    Guid Id,
    string Kind,
    string Subject,
    string HtmlBody,
    string TextBody,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ExpiresAtUtc);

/// <summary>
/// Письмо, взятое обработчиком очереди в аренду
/// </summary>
/// <param name="LeaseId">Идентификатор аренды: отметку о результате принимает только текущий арендатор</param>
/// <param name="Attempts">Номер текущей попытки, начиная с 1</param>
public sealed record OutboxMessage(
    Guid Id,
    Guid LeaseId,
    string Kind,
    string Recipient,
    string Subject,
    string HtmlBody,
    string TextBody,
    int Attempts,
    DateTimeOffset? ExpiresAtUtc);
