using System.Text.Json.Serialization;

namespace Api.Errors;

/// <summary>
/// Тело любого ответа об ошибке: короткий код, понятное сообщение и идентификатор запроса.
/// Технические подробности (стек, внутренние сообщения) в тело не попадают, только в журнал с тем же traceId
/// </summary>
/// <param name="Code">Машинный код ошибки из каталога backend/docs/API_ERRORS.md</param>
/// <param name="Message">Сообщение для пользователя на русском</param>
internal record ApiError(string Code, string Message)
{
    /// <summary>
    /// Идентификатор запроса для поиска записи в журнале; заполняется конвейером обработки ошибок
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TraceId { get; init; }

    /// <summary>
    /// Ошибки отдельных полей запроса (ключ — имя поля в camelCase)
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, string[]>? Errors { get; init; }
}

/// <summary>
/// Исчерпание или расход попыток (пароль, флаг): к общему формату добавляются остаток попыток и время до разблокировки.
/// Поля выводятся всегда (в том числе null) — на них опираются форма входа и сдача флага
/// </summary>
internal sealed record AttemptLimitError(
    string Code,
    string Message,
    int RemainingAttempts,
    int? RetryAfterSeconds,
    DateTimeOffset? UnlockAtUtc) : ApiError(Code, Message);

/// <summary>
/// Отказ по лимиту частоты (восстановление пароля, повторное письмо): клиент показывает, через сколько секунд повторить
/// </summary>
internal sealed record RateLimitedError(string Code, string Message, int RetryAfterSeconds) : ApiError(Code, Message);
