using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Api.Errors;

/// <summary>
/// Подключение единого формата ошибок API
/// </summary>
public static class ApiErrorsStartUp
{
    /// <summary>
    /// Ошибки модели в формате { code, message, traceId, errors } и traceId в ответах контроллеров об ошибках
    /// </summary>
    public static IServiceCollection AddCyberApiErrors(this IServiceCollection services)
    {
        services.Configure<ApiBehaviorOptions>(options =>
        {
            options.SuppressMapClientErrors = true;
            options.InvalidModelStateResponseFactory = ApiErrors.FromModelState;
        });
        services.Configure<MvcOptions>(options => options.Filters.Add(new ApiErrorTraceIdFilter()));

        return services;
    }

    /// <summary>
    /// Тело { code, message, traceId } для ответов без тела: 401/403 аутентификации, 404 маршрута, 405, 415
    /// </summary>
    public static IApplicationBuilder UseCyberApiStatusCodePages(this IApplicationBuilder app)
    {
        return app.UseStatusCodePages(ApiErrors.HandleStatusCodeAsync);
    }
}

/// <summary>
/// Добавляет traceId в тела ошибок, которые контроллер вернул сам (например, 401 входа с остатком попыток)
/// </summary>
internal sealed class ApiErrorTraceIdFilter : IAlwaysRunResultFilter
{
    /// <inheritdoc />
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is ObjectResult { Value: ApiError { TraceId: null } error } result)
        {
            result.Value = error with { TraceId = ApiErrors.TraceIdOf(context.HttpContext) };
        }
    }

    /// <inheritdoc />
    public void OnResultExecuted(ResultExecutedContext context)
    {
    }
}
