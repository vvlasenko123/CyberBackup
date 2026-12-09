using System.Diagnostics;
using System.Globalization;
using Application.Abstractions.Services;
using Application.Abstractions.Services.Auth;
using Application.Abstractions.Services.Laboratories;
using Application.Abstractions.Services.Mail;
using Infrastructure.Exceptions;
using Infrastructure.Exceptions.Base;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Api.Errors;

/// <summary>
/// Единый формат ошибок API: статус, код и сообщение из каталога backend/docs/API_ERRORS.md плюс traceId.
/// Технические подробности пишутся только в журнал с тем же traceId
/// </summary>
internal static class ApiErrors
{
    /// <summary>
    /// Категория журнала для ответов об ошибках
    /// </summary>
    internal const string LoggerCategory = "Api.Errors";

    /// <summary>
    /// Текст ошибки поля, когда исходное сообщение техническое (английское, из парсера JSON и т.п.)
    /// </summary>
    internal const string InvalidFieldMessage = "Некорректное значение";

    /// <summary>
    /// Идентификатор запроса: W3C trace id текущей активности (совпадает с трассировкой), иначе TraceIdentifier
    /// </summary>
    internal static string TraceIdOf(HttpContext context)
    {
        var activity = Activity.Current;

        return activity is not null && activity.IdFormat == ActivityIdFormat.W3C
            ? activity.TraceId.ToHexString()
            : context.TraceIdentifier;
    }

    /// <summary>
    /// Обработчик для UseExceptionHandler: пишет журнал с деталями и отвечает телом без деталей
    /// </summary>
    internal static Task HandleExceptionAsync(HttpContext context)
    {
        var exception = context.Features.Get<IExceptionHandlerFeature>()!.Error;
        if (exception is PasswordAttemptsLimitedException limited)
        {
            context.Response.Headers.RetryAfter =
                limited.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
        }
        if (exception is FlagAttemptsExceededException flagLimited)
        {
            context.Response.Headers.RetryAfter =
                flagLimited.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
        }
        if (exception is RequestRateLimitedException rateLimited)
        {
            context.Response.Headers.RetryAfter =
                rateLimited.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
        }

        var (status, error) = FromException(exception);
        var traceId = TraceIdOf(context);
        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(LoggerCategory);
        if (status >= StatusCodes.Status500InternalServerError)
        {
            logger.LogError(exception,
                "Ошибка {Status} {Code} на {Method} {Path}, traceId {TraceId}",
                status, error.Code, context.Request.Method, context.Request.Path.Value, traceId);
        }
        else
        {
            logger.LogInformation(
                "Ответ {Status} {Code} на {Method} {Path} ({ExceptionType}), traceId {TraceId}",
                status, error.Code, context.Request.Method, context.Request.Path.Value,
                exception.GetType().Name, traceId);
        }

        context.Response.StatusCode = status;
        return WriteAsync(context, error with { TraceId = traceId });
    }

    /// <summary>
    /// Обработчик для UseStatusCodePages: тело для «голых» статусов (401/403 от аутентификации, 404 маршрута, 405, 415)
    /// </summary>
    internal static Task HandleStatusCodeAsync(StatusCodeContext context)
    {
        var httpContext = context.HttpContext;
        var status = httpContext.Response.StatusCode;
        var traceId = TraceIdOf(httpContext);
        httpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(LoggerCategory)
            .LogDebug("Ответ {Status} без тела на {Method} {Path}, traceId {TraceId}",
                status, httpContext.Request.Method, httpContext.Request.Path.Value, traceId);

        return WriteAsync(httpContext, FromStatus(status) with { TraceId = traceId });
    }

    /// <summary>
    /// Ответ на ошибки привязки модели: 400 request.invalid с ошибками полей или 413, если не влезло тело формы
    /// </summary>
    internal static IActionResult FromModelState(ActionContext context)
    {
        var traceId = TraceIdOf(context.HttpContext);
        var logger = context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger(LoggerCategory);
        var exceptions = context.ModelState.Values
            .SelectMany(entry => entry.Errors)
            .Select(error => error.Exception)
            .OfType<Exception>()
            .ToList();
        if (IsBodyTooLarge(context.HttpContext, context.ModelState, exceptions))
        {
            logger.LogInformation("Ответ 413 на {Method} {Path}: тело запроса больше лимита, traceId {TraceId}",
                context.HttpContext.Request.Method, context.HttpContext.Request.Path.Value, traceId);

            return new ObjectResult(FromStatus(StatusCodes.Status413PayloadTooLarge) with { TraceId = traceId })
            {
                StatusCode = StatusCodes.Status413PayloadTooLarge
            };
        }

        var errors = FieldErrors(context.ModelState);
        logger.LogInformation(
            "Ответ 400 request.invalid на {Method} {Path}, поля {Fields}, traceId {TraceId}",
            context.HttpContext.Request.Method, context.HttpContext.Request.Path.Value,
            string.Join(',', errors.Keys), traceId);
        foreach (var exception in exceptions)
        {
            logger.LogDebug(exception, "Ошибка привязки модели, traceId {TraceId}", traceId);
        }

        return new BadRequestObjectResult(FromStatus(StatusCodes.Status400BadRequest) with
        {
            TraceId = traceId,
            Errors = errors.Count == 0 ? null : errors
        });
    }

    internal static (int Status, ApiError Error) FromException(Exception exception) => exception switch
    {
        EmailNotConfiguredException =>
            (StatusCodes.Status503ServiceUnavailable, new ApiError(ErrorCodes.MailNotConfigured, "Отправка почты не настроена")),
        EmailDeliveryException =>
            (StatusCodes.Status502BadGateway, new ApiError(ErrorCodes.MailDeliveryFailed, "SMTP-сервер не подтвердил отправку письма")),
        RequestRateLimitedException error =>
            (StatusCodes.Status429TooManyRequests, new RateLimitedError(PasswordAttemptResponses.RateLimited,
                $"Слишком много запросов. Повторите через {RussianSeconds(error.RetryAfterSeconds)}",
                error.RetryAfterSeconds)),
        PasswordAttemptsLimitedException error =>
            (StatusCodes.Status429TooManyRequests, (ApiError)PasswordAttemptResponses.Limited(error)),
        FlagAttemptsExceededException error =>
            (StatusCodes.Status429TooManyRequests, FlagAttemptResponses.Exceeded(error)),
        InvalidPasswordAttemptException error =>
            (StatusCodes.Status400BadRequest,
                (ApiError)PasswordAttemptResponses.Invalid(PasswordAttemptResponses.InvalidPassword, error)),
        BaseException error => (StatusFor(error.Code), new ApiError(error.Code, error.Message)),
        CodedBadRequestException error => (StatusFor(error.Code), new ApiError(error.Code, error.Message)),
        BadHttpRequestException error => (error.StatusCode, FromStatus(error.StatusCode)),
        // Сервисы профиля и аватара сообщают об отсутствии пользователя или аватара так; текст не раскрываем
        KeyNotFoundException => (StatusCodes.Status404NotFound, FromStatus(StatusCodes.Status404NotFound)),
        _ => (StatusCodes.Status500InternalServerError, FromStatus(StatusCodes.Status500InternalServerError))
    };

    internal static int StatusFor(string code) => code switch
    {
        ErrorCodes.AuthAccountDeactivated or ErrorCodes.AuthInvalidCredentials or ErrorCodes.AuthInvalidToken or
        ErrorCodes.AuthSessionExpired
            => StatusCodes.Status401Unauthorized,
        ErrorCodes.LaboratoryGroupsForbidden or ErrorCodes.UserRoleForbidden or ErrorCodes.UserSelfDeleteForbidden
            => StatusCodes.Status403Forbidden,
        ErrorCodes.GroupNotFound or ErrorCodes.GroupMemberNotFound or ErrorCodes.UserNotFound or
        ErrorCodes.GradebookNotFound or ErrorCodes.LaboratoryNotFound or ErrorCodes.LaboratoryHintNotFound or
        ErrorCodes.LaboratoryReportNotFound or ErrorCodes.LaboratoryReportVersionNotFound or ErrorCodes.LaboratoryManualNotFound or
        ErrorCodes.QuestionNotFound or ErrorCodes.QuestionAttachmentNotFound or
        ErrorCodes.PostNotFound
            => StatusCodes.Status404NotFound,
        ErrorCodes.UserEmailTaken or ErrorCodes.AuthEmailAlreadyConfirmed or ErrorCodes.QuestionClosed or ErrorCodes.LaboratoryFlagDisabled or
        ErrorCodes.LaboratoryReportDeadlineExpired or ErrorCodes.LaboratoryReportPendingReview or
        ErrorCodes.LaboratoryReportAcceptedFinal or ErrorCodes.LaboratoryReportNotPendingReview or
        ErrorCodes.LaboratoryReportResubmitForbidden or ErrorCodes.LaboratoryPersonalFlagsUnavailable or
        ErrorCodes.LaboratoryFlagSecretUnavailable or ErrorCodes.LaboratoryArchived or
        ErrorCodes.RequestIdempotencyKeyReused
            => StatusCodes.Status409Conflict,
        ErrorCodes.LaboratoryReportFileTooLarge or ErrorCodes.LaboratoryManualFileTooLarge => StatusCodes.Status413PayloadTooLarge,
        // CB-17: форум
        ErrorCodes.ForumTopicNotFound or ErrorCodes.ForumReplyNotFound => StatusCodes.Status404NotFound,
        ErrorCodes.ForumAcceptForbidden => StatusCodes.Status403Forbidden,
        _ => StatusCodes.Status400BadRequest
    };

    private static string RussianSeconds(int seconds) => seconds >= 120
        ? $"{(int)Math.Ceiling(seconds / 60.0)} мин"
        : $"{seconds} с";

    /// <summary>Отказ в продлении сессии. Причина (истёк, отозван, повтор) не раскрывается.</summary>
    internal static readonly ApiError SessionExpired = new(ErrorCodes.AuthSessionExpired, "Сессия истекла. Войдите снова");

    internal static ApiError FromStatus(int status) => status switch
    {
        StatusCodes.Status400BadRequest => new(ErrorCodes.RequestInvalid, "Проверьте данные запроса"),
        StatusCodes.Status401Unauthorized => new(ErrorCodes.AuthRequired, "Требуется авторизация"),
        StatusCodes.Status403Forbidden => new(ErrorCodes.AccessForbidden, "Недостаточно прав для выполнения операции"),
        StatusCodes.Status404NotFound => new(ErrorCodes.ResourceNotFound, "Ресурс не найден"),
        StatusCodes.Status405MethodNotAllowed => new(ErrorCodes.RequestMethodNotAllowed, "Метод запроса не поддерживается"),
        StatusCodes.Status408RequestTimeout => new(ErrorCodes.RequestTimeout, "Запрос передавался слишком долго"),
        StatusCodes.Status409Conflict => new(ErrorCodes.ResourceConflict, "Операция конфликтует с текущим состоянием ресурса"),
        StatusCodes.Status413PayloadTooLarge => new(ErrorCodes.RequestTooLarge, "Превышен допустимый размер запроса"),
        StatusCodes.Status415UnsupportedMediaType => new(ErrorCodes.RequestUnsupportedMediaType, "Формат запроса не поддерживается"),
        StatusCodes.Status429TooManyRequests => new(ErrorCodes.RequestRateLimited, "Слишком много запросов, повторите позже"),
        >= 500 => new(ErrorCodes.ServerInternalError, "Внутренняя ошибка сервера"),
        _ => new(ErrorCodes.RequestRejected, "Не удалось обработать запрос")
    };

    private static Task WriteAsync(HttpContext context, ApiError error)
    {
        // object: сериализуется фактический тип (например, PasswordAttemptError с остатком попыток)
        return context.Response.WriteAsJsonAsync<object>(error, context.RequestAborted);
    }

    /// <summary>
    /// Превышение лимита тела при чтении формы MVC превращает в ошибку модели (ValueProviderException хранит
    /// только текст), поэтому 413 распознаётся по Content-Length, исключению или тексту ошибки лимита
    /// </summary>
    private static bool IsBodyTooLarge(HttpContext context, ModelStateDictionary modelState, IEnumerable<Exception> exceptions)
    {
        var limit = context.Features.Get<IHttpMaxRequestBodySizeFeature>()?.MaxRequestBodySize;
        if (limit is not null && context.Request.ContentLength > limit)
        {
            return true;
        }

        foreach (var exception in exceptions)
        {
            for (var current = exception; current is not null; current = current.InnerException)
            {
                if (current is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } ||
                    (current is InvalidDataException && IsLimitMessage(current.Message)))
                {
                    return true;
                }
            }
        }

        return modelState.Values
            .SelectMany(entry => entry.Errors)
            .Any(error => IsLimitMessage(error.ErrorMessage));
    }

    private static bool IsLimitMessage(string? message)
    {
        return message is not null &&
               (message.Contains("body too large", StringComparison.OrdinalIgnoreCase) ||
                (message.Contains("limit", StringComparison.OrdinalIgnoreCase) &&
                 message.Contains("exceeded", StringComparison.OrdinalIgnoreCase)));
    }

    private static Dictionary<string, string[]> FieldErrors(ModelStateDictionary modelState)
    {
        var result = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var (key, entry) in modelState)
        {
            if (entry.Errors.Count == 0)
            {
                continue;
            }

            var field = FieldName(key);
            if (field.Length == 0)
            {
                continue;
            }

            result[field] = entry.Errors
                .Select(error => SafeMessage(error.ErrorMessage))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
        }

        return result;
    }

    /// <summary>
    /// "$.email" / "Email" / "Items[0].Name" → "email" / "email" / "items[0].name"
    /// </summary>
    internal static string FieldName(string key)
    {
        var trimmed = key.StartsWith('$') ? key.TrimStart('$').TrimStart('.') : key;
        if (trimmed.Length == 0)
        {
            return string.Empty;
        }

        return string.Join('.', trimmed.Split('.').Select(part =>
            part.Length == 0 ? part : char.ToLowerInvariant(part[0]) + part[1..]));
    }

    /// <summary>
    /// Сообщения атрибутов проекта написаны по-русски; всё остальное (тексты ASP.NET и парсера JSON
    /// с путями, типами и позициями) заменяется общим текстом
    /// </summary>
    internal static string SafeMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message) || !message.Any(IsCyrillic))
        {
            return InvalidFieldMessage;
        }

        return message;
    }

    private static bool IsCyrillic(char c) => c is >= 'Ѐ' and <= 'ӿ';
}
