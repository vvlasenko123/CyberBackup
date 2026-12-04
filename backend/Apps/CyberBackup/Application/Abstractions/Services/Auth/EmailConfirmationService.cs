using Application.Abstractions.Services.Mail;
using Domain.Auth;
using Domain.Mail;
using Domain.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Application.Abstractions.Services.Auth;

/// <summary>
/// Письмо подтверждения адреса для новой учётной записи или нового адреса
/// </summary>
public interface IEmailConfirmationService
{
    /// <summary>
    /// Поставить письмо в очередь, если адрес пользователя не подтверждён
    /// </summary>
    /// <returns><c>true</c>, если письмо поставлено в очередь</returns>
    Task<bool> SendAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// То же, но ошибка не прерывает вызывающий сценарий (создание пользователя): пользователь сможет запросить
    /// письмо повторно
    /// </summary>
    Task TrySendAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Письма многим новым пользователям одним запросом (массовый импорт); ошибка только пишется в журнал
    /// </summary>
    Task TrySendManyAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);
}

/// <inheritdoc />
public sealed class EmailConfirmationService : IEmailConfirmationService
{
    private readonly IUserActionTokenRepository _tokens;
    private readonly TimeProvider _time;
    private readonly AccountEmailOptions _options;
    private readonly ILogger<EmailConfirmationService> _logger;

    public EmailConfirmationService(
        IUserActionTokenRepository tokens,
        TimeProvider time,
        IOptions<AccountEmailOptions> options,
        ILogger<EmailConfirmationService> logger)
    {
        _tokens = tokens;
        _time = time;
        _options = options.Value;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task<bool> SendAsync(Guid userId, CancellationToken cancellationToken)
    {
        var issue = Issue(userId, _time.GetUtcNow());
        return _tokens.IssueEmailConfirmationAsync(issue.UserId, issue.Token, issue.Mail, cancellationToken);
    }

    /// <inheritdoc />
    public async Task TrySendManyAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        try
        {
            await _tokens.IssueEmailConfirmationsAsync(userIds.Select(x => Issue(x, now)).ToList(), cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "Не удалось поставить письма подтверждения адреса для {Count} пользователей",
                userIds.Count);
        }
    }

    private EmailConfirmationIssue Issue(Guid userId, DateTimeOffset now)
    {
        var lifetime = TimeSpan.FromHours(_options.EmailConfirmationLifetimeHours);
        var (token, hash) = AccountTokens.Create();
        var mail = AccountEmailTemplates.EmailConfirmation(AccountLinks.ConfirmEmail(_options, token), lifetime);

        return new EmailConfirmationIssue(
            userId,
            new NewUserToken(UUIDNext.Uuid.NewSequential(), hash, now, now + lifetime),
            new OutboxEmail(UUIDNext.Uuid.NewSequential(), AccountEmailTemplates.EmailConfirmationKind,
                mail.Subject, mail.HtmlBody, mail.TextBody, now, now + lifetime));
    }

    /// <inheritdoc />
    public async Task TrySendAsync(Guid userId, CancellationToken cancellationToken)
    {
        try
        {
            await SendAsync(userId, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "Не удалось поставить письмо подтверждения адреса для пользователя {UserId}", userId);
        }
    }
}

/// <summary>
/// Ссылки из писем. Токен передаётся во фрагменте (#token=…): фрагмент не уходит на сервер фронта и в Referer
/// </summary>
public static class AccountLinks
{
    public static string ResetPassword(AccountEmailOptions options, string token) =>
        $"{options.BaseUrl}/reset-password#token={token}";

    public static string ConfirmEmail(AccountEmailOptions options, string token) =>
        $"{options.BaseUrl}/confirm-email#token={token}";
}
