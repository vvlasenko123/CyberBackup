using System.Globalization;
using System.Threading.RateLimiting;
using Api.Errors;
using Infrastructure.Exceptions;
using Microsoft.AspNetCore.RateLimiting;

namespace Api.Extensions;

/// <summary>
/// Ограничение частоты анонимной саморегистрации: окно на каждый IP-адрес клиента
/// </summary>
public static class RegisterRateLimit
{
    /// <summary>
    /// Имя политики для <see cref="EnableRateLimitingAttribute"/>
    /// </summary>
    public const string PolicyName = "auth-register";

    /// <summary>
    /// Сколько регистраций разрешено с одного IP за окно
    /// </summary>
    public const int PermitLimit = 10;

    /// <summary>
    /// Длина окна
    /// </summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
}

/// <summary>
/// CB-17: частота создания тем и ответов форума — окно на каждого вошедшего пользователя (claim sub)
/// </summary>
public static class ForumRateLimit
{
    /// <summary>Политика создания тем</summary>
    public const string TopicPolicy = "forum-topic";

    /// <summary>Политика ответов</summary>
    public const string ReplyPolicy = "forum-reply";

    /// <summary>Тем за окно на пользователя</summary>
    public const int TopicPermitLimit = 5;

    /// <summary>Окно для тем</summary>
    public static readonly TimeSpan TopicWindow = TimeSpan.FromMinutes(10);

    /// <summary>Ответов за окно на пользователя</summary>
    public const int ReplyPermitLimit = 20;

    /// <summary>Окно для ответов</summary>
    public static readonly TimeSpan ReplyWindow = TimeSpan.FromMinutes(5);
}

/// <summary>
/// CB-11: частота приёма телеметрии фронтенда — окно на IP (маршрут анонимный: ошибки экрана входа тоже нужны)
/// </summary>
public static class ClientTelemetryRateLimit
{
    /// <summary>Имя политики</summary>
    public const string PolicyName = "client-telemetry";

    /// <summary>Пачек за окно с одного IP. Клиент шлёт пачку при уходе со страницы и не больше 10 ошибок за сессию,
    /// поэтому лимит с запасом покрывает аудиторию за общим NAT вуза; лишнее просто не записывается</summary>
    public const int PermitLimit = 120;

    /// <summary>Длина окна</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Регистрация встроенного ASP.NET Core RateLimiter
/// </summary>
public static class RateLimitingExtensions
{
    /// <summary>
    /// Добавить политики ограничения частоты: <see cref="RegisterRateLimit"/> и <see cref="ForumRateLimit"/>
    /// </summary>
    public static IServiceCollection AddCyberRateLimiting(this IServiceCollection services)
    {
        services.AddSingleton<RateLimitingRegistered>();
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = WriteRejectionAsync;

            // Отдельный счётчик на каждый IP, без общей блокировки: секционированный лимитер
            options.AddPolicy(RegisterRateLimit.PolicyName, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = RegisterRateLimit.PermitLimit,
                        Window = RegisterRateLimit.Window,
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));

            options.AddPolicy(ForumRateLimit.TopicPolicy, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    "topic:" + UserPartition(context),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = ForumRateLimit.TopicPermitLimit,
                        Window = ForumRateLimit.TopicWindow,
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));

            options.AddPolicy(ForumRateLimit.ReplyPolicy, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    "reply:" + UserPartition(context),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = ForumRateLimit.ReplyPermitLimit,
                        Window = ForumRateLimit.ReplyWindow,
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));

            options.AddPolicy(ClientTelemetryRateLimit.PolicyName, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    "telemetry:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = ClientTelemetryRateLimit.PermitLimit,
                        Window = ClientTelemetryRateLimit.Window,
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));
        });

        return services;
    }

    /// <summary>
    /// Подключить middleware ограничения частоты. Хосты, которые не вызывали
    /// <see cref="AddCyberRateLimiting"/> (часть тестовых), работают без него
    /// </summary>
    public static IApplicationBuilder UseCyberRateLimiting(this IApplicationBuilder app)
    {
        if (app.ApplicationServices.GetService<RateLimitingRegistered>() is null)
        {
            return app;
        }

        return app.UseRateLimiter();
    }

    // Маршруты форума доступны только вошедшим, поэтому ключ — пользователь, а не IP (общий NAT вуза)
    private static string UserPartition(HttpContext context) =>
        context.User.FindFirst("sub")?.Value
        ?? context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
        ?? "ip:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown");

    private static async ValueTask WriteRejectionAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var policy = context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
        var isForum = policy is ForumRateLimit.TopicPolicy or ForumRateLimit.ReplyPolicy;
        var fallbackWindow = policy switch
        {
            ForumRateLimit.TopicPolicy => ForumRateLimit.TopicWindow,
            ForumRateLimit.ReplyPolicy => ForumRateLimit.ReplyWindow,
            ClientTelemetryRateLimit.PolicyName => ClientTelemetryRateLimit.Window,
            _ => RegisterRateLimit.Window
        };
        var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var value)
            ? value
            : fallbackWindow;
        var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));

        context.HttpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        var error = isForum
            ? new ApiError(ErrorCodes.ForumRateLimited, "Слишком часто. Подождите немного и отправьте снова — текст сохранится")
            : new ApiError(PasswordAttemptResponses.RateLimited, "Слишком много попыток. Повторите позже");
        await context.HttpContext.Response.WriteAsJsonAsync(
            error with { TraceId = ApiErrors.TraceIdOf(context.HttpContext) },
            cancellationToken);
    }

    /// <summary>
    /// Признак того, что сервисы ограничения частоты зарегистрированы
    /// </summary>
    private sealed class RateLimitingRegistered;
}
