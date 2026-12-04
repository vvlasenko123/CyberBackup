using Microsoft.AspNetCore.Diagnostics;

namespace Api.Errors;

/// <summary>
/// Подключение единого обработчика ошибок API (<see cref="ApiErrors"/>)
/// </summary>
public static class ApiErrorsApplicationBuilderExtensions
{
    /// <summary>
    /// Отвечать на необработанные исключения телом <c>{ code, message, traceId }</c> со статусом из <see cref="ApiErrors"/>.
    /// Тот же вызов используют продакшен (<c>StartUp.Configure</c>) и хост-тесты
    /// </summary>
    public static IApplicationBuilder UseApiExceptionHandler(this IApplicationBuilder app) =>
        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            ExceptionHandler = ApiErrors.HandleExceptionAsync,
            AllowStatusCode404Response = true,
            // Запись с деталями и traceId делает ApiErrors.HandleExceptionAsync; стандартная запись дублировала бы её без traceId
            SuppressDiagnosticsCallback = _ => true
        });
}
