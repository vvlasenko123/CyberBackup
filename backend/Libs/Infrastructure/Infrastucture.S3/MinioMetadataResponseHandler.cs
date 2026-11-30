using System.Net;

namespace Infrastucture.S3;

/// <summary>
/// Поддерживает ответ MinIO на HEAD-запрос с диапазоном в MinIO SDK 7.
/// </summary>
public sealed class MinioMetadataResponseHandler(HttpMessageHandler innerHandler) : DelegatingHandler(innerHandler)
{
    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);

        // SDK 7 forwards the GET range to its metadata HEAD request, but rejects
        // MinIO's successful 206 response there. Only adapt this metadata status;
        // preserve GET ranges, streamed bodies and all error responses.
        if (request.Method == HttpMethod.Head && request.Headers.Range is not null &&
            response.StatusCode == HttpStatusCode.PartialContent)
        {
            response.StatusCode = HttpStatusCode.OK;
        }

        return response;
    }
}
