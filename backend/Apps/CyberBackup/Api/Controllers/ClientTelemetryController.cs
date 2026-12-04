using Api.Errors;
using Api.Extensions;
using Api.Observability.ClientTelemetry;
using Infrastructure.Core.Controllers.Public;
using Infrastructure.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Security.Host.Cors.Options;

namespace Api.Controllers;

/// <summary>
/// CB-11: приём ошибок JavaScript и Web Vitals из браузера. Анонимный: экран входа и восстановления пароля —
/// первые экраны пользователя, и ошибки там важнее всего. Защита — лимит частоты на IP, тело не больше 16 КБ,
/// строгая схема, проверка Origin (браузер на чужом сайте не может слать сюда события), очистка текста.
/// Пользователь, IP и query string не записываются. Тело — JSON с Content-Type text/plain или application/json:
/// <c>navigator.sendBeacon</c> отправляет text/plain без предварительного запроса CORS
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/v1/client-telemetry")]
public sealed class ClientTelemetryController : PublicController
{
    private readonly ClientTelemetryRecorder _recorder;
    private readonly IOptions<CyberCorsOptions> _cors;

    /// <summary>Создать контроллер</summary>
    public ClientTelemetryController(ClientTelemetryRecorder recorder, IOptions<CyberCorsOptions> cors)
    {
        _recorder = recorder;
        _cors = cors;
    }

    /// <summary>
    /// Принять пачку событий: 202 без тела; 400 — не та схема; 403 — чужой Origin; 413 — больше 16 КБ; 429 — лимит
    /// </summary>
    [HttpPost]
    [EnableRateLimiting(ClientTelemetryRateLimit.PolicyName)]
    [RequestSizeLimit(ClientTelemetryRecorder.MaxBodyBytes)]
    public async Task<IActionResult> Collect(CancellationToken cancellationToken)
    {
        var origin = Request.Headers.Origin.ToString();
        if (origin.Length > 0 && !(_cors.Value.Origins ?? []).Contains(origin, StringComparer.OrdinalIgnoreCase))
        {
            ClientTelemetryRecorder.Rejected("origin");
            return StatusCode(StatusCodes.Status403Forbidden,
                new ApiError(ErrorCodes.AccessForbidden, "Источник запроса не разрешён"));
        }

        var body = await ReadBodyAsync(cancellationToken);
        if (body is null)
        {
            ClientTelemetryRecorder.Rejected("too_large");
            return StatusCode(StatusCodes.Status413PayloadTooLarge,
                new ApiError(ErrorCodes.RequestTooLarge, "Слишком большой пакет телеметрии"));
        }

        var batch = ClientTelemetryRecorder.Parse(body);
        if (batch is null)
        {
            ClientTelemetryRecorder.Rejected("invalid");
            return BadRequest(new ApiError(ErrorCodes.RequestInvalid, "Некорректный пакет телеметрии"));
        }

        _recorder.Record(batch);
        return Accepted();
    }

    // null — тело больше лимита (Content-Length может отсутствовать, поэтому считаем фактически прочитанное)
    private async Task<byte[]?> ReadBodyAsync(CancellationToken cancellationToken)
    {
        if (Request.ContentLength > ClientTelemetryRecorder.MaxBodyBytes)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        try
        {
            int read;
            while ((read = await Request.Body.ReadAsync(chunk, cancellationToken)) > 0)
            {
                if (buffer.Length + read > ClientTelemetryRecorder.MaxBodyBytes)
                {
                    return null;
                }

                buffer.Write(chunk, 0, read);
            }
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return null;
        }

        return buffer.ToArray();
    }
}
