using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Api;
using Api.Controllers;
using Api.Errors;
using Api.Extensions;
using Api.Observability;
using Infrastructure.Auth.Options;
using Infrastructure.Core.Controllers;
using Infrastructure.Exceptions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Security.Host.Cors;
using Security.Host.Cors.Options;
using Tests.Support;
using Xunit;

namespace Api.Tests;

/// <summary>
/// CB-11: приём телеметрии фронтенда через настоящий конвейер StartUp.Configure (rate limiter, обработчик ошибок)
/// и корреляция: traceId в теле ошибки — тот же trace id, что у серверного спана OpenTelemetry
/// </summary>
[Collection(MetricsCollection.Name)]
public sealed class ClientTelemetryApiTests : IDisposable
{
    private const string Route = "/public/api/v1/client-telemetry";
    private const string AppOrigin = "http://localhost:5173";
    private const string ValidBatch = """
        {"release":"1.2.3","events":[
          {"type":"error","source":"error","route":"/labs/42?tab=report","message":"Сбой у ivan@urfu.ru","stack":"at a (/assets/index.js?v=1:1:2)"},
          {"type":"vital","name":"LCP","value":1800,"route":"/labs"}
        ]}
        """;

    private readonly CapturingLoggerFactory _logs = new();
    private readonly List<Activity> _spans = [];
    private IHost? _host;
    private HttpClient? _client;

    public void Dispose()
    {
        _client?.Dispose();
        _host?.Dispose();
    }

    [Fact]
    public async Task Anonymous_beacon_with_text_plain_is_accepted_and_logged_without_personal_data()
    {
        var client = Start();
        using var request = Post(ValidBatch, "text/plain;charset=UTF-8", AppOrigin);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var entry = Assert.Single(_logs.Entries, x => x.Category == "Api.ClientTelemetry" && x.Level == LogLevel.Warning);
        Assert.Contains("/labs/:id", entry.Message);
        Assert.Contains("1.2.3", entry.Message);
        Assert.DoesNotContain("ivan@urfu.ru", entry.Message);
        Assert.DoesNotContain("tab=report", entry.Message);
        Assert.DoesNotContain("v=1", entry.Message);
    }

    [Fact]
    public async Task Cross_origin_response_exposes_the_server_date_for_deadlines()
    {
        var client = Start();
        using var request = Post(ValidBatch, "text/plain;charset=UTF-8", AppOrigin);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.True(response.Headers.TryGetValues("Access-Control-Expose-Headers", out var exposed));
        Assert.Contains("Date", string.Join(',', exposed!).Split(',', StringSplitOptions.TrimEntries));
    }

    [Fact]
    public async Task Json_content_type_without_origin_is_accepted()
    {
        var client = Start();

        using var response = await client.SendAsync(Post(ValidBatch, "application/json", origin: null));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task Foreign_origin_is_403()
    {
        var client = Start();

        using var response = await client.SendAsync(Post(ValidBatch, "text/plain", "https://evil.example"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertError(response, ErrorCodes.AccessForbidden);
        Assert.DoesNotContain(_logs.Entries, x => x.Category == "Api.ClientTelemetry");
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"events":[]}""")]
    [InlineData("""{"events":[{"type":"vital","name":"LCP","value":"fast"}]}""")]
    public async Task Malformed_batch_is_400(string body)
    {
        var client = Start();

        using var response = await client.SendAsync(Post(body, "text/plain", AppOrigin));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertError(response, ErrorCodes.RequestInvalid);
    }

    [Fact]
    public async Task Body_over_16_kb_is_413()
    {
        var client = Start();
        var body = """{"events":[{"type":"error","message":" """ + new string('x', 17 * 1024) + """ "}]}""";

        using var response = await client.SendAsync(Post(body, "text/plain", AppOrigin));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task Requests_over_the_per_ip_limit_get_429()
    {
        var client = Start();
        for (var i = 0; i < ClientTelemetryRateLimit.PermitLimit; i++)
        {
            using var accepted = await client.SendAsync(Post(ValidBatch, "text/plain", AppOrigin));
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        }

        using var limited = await client.SendAsync(Post(ValidBatch, "text/plain", AppOrigin));

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.Contains("Retry-After"));
    }

    [Fact]
    public async Task Error_trace_id_is_the_trace_id_of_the_exported_server_span_without_private_attributes()
    {
        var client = Start(observability: true);
        using var request = Post("not json", "text/plain", AppOrigin);
        request.RequestUri = new Uri(Route + "?token=secret-value", UriKind.Relative);
        request.Headers.UserAgent.ParseAdd("Mozilla/5.0");

        using var response = await client.SendAsync(request);

        var traceId = await AssertError(response, ErrorCodes.RequestInvalid);
        _host!.Services.GetRequiredService<TracerProvider>().ForceFlush();
        // TestServer отдаёт ответ раньше, чем завершается серверная активность
        var span = await WaitForServerSpanAsync();

        Assert.Equal(span.TraceId.ToHexString(), traceId);
        Assert.Null(span.GetTagItem("url.query"));
        Assert.Null(span.GetTagItem("user_agent.original"));
        Assert.Null(span.GetTagItem("client.address"));
        Assert.Equal("public/api/v1/client-telemetry", span.GetTagItem("http.route"));
    }

    [Fact]
    public void Observability_is_off_by_default_and_registers_only_the_telemetry_endpoint()
    {
        Start();

        Assert.Null(_host!.Services.GetService<TracerProvider>());
        Assert.Null(_host.Services.GetService<IHealthCheckPublisher>());
        Assert.False(_host.Services.GetRequiredService<IOptions<ObservabilityOptions>>().Value.Enabled);
    }

    [Fact]
    public void Enabled_observability_with_an_invalid_endpoint_fails_on_start()
    {
        var options = new ObservabilityOptions { Enabled = true, OtlpEndpoint = "collector:4317" };

        Assert.True(options.Validate(null, options).Failed);
        Assert.True(options.Validate(null, new ObservabilityOptions { Enabled = true, TraceSampleRatio = 2 }).Failed);
        Assert.True(options.Validate(null, new ObservabilityOptions { Enabled = false, OtlpEndpoint = "x" }).Succeeded);
    }

    private HttpClient Start(bool observability = false)
    {
        var settings = new Dictionary<string, string?>();
        if (observability)
        {
            settings["ObservabilityOptions:Enabled"] = "true";
            // Коллектора нет: экспорт падает молча, запросы обслуживаются
            settings["ObservabilityOptions:OtlpEndpoint"] = "http://127.0.0.1:9";
            settings["ObservabilityOptions:ExportLogs"] = "false";
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        _host = new HostBuilder()
            .ConfigureLogging(logging => logging.ClearProviders().AddProvider(_logs).SetMinimumLevel(LogLevel.Debug))
            .ConfigureWebHost(web => web
                .UseTestServer()
                .UseEnvironment("Testing")
                .UseConfiguration(configuration)
                .ConfigureServices((context, services) =>
                {
                    services.AddCyberControllers();
                    services.AddControllers().AddApplicationPart(typeof(ClientTelemetryController).Assembly);
                    services.AddCyberApiErrors();
                    services.AddCyberDefaultCors();
                    services.AddSingleton<IOptions<CyberCorsOptions>>(
                        Options.Create(new CyberCorsOptions { Origins = [AppOrigin] }));
                    services.AddHealthChecks();
                    services.AddSignalR();
                    services.AddSingleton<IOptions<JwtOptions>>(Options.Create(new JwtOptions
                    {
                        Issuer = "telemetry-tests", Audience = "telemetry-tests",
                        SigningKey = "telemetry-tests-signing-key-at-least-32-bytes"
                    }));
                    services.AddCyberJwtAuthentication();
                    services.AddCyberRateLimiting();
                    services.AddCyberObservability(configuration, context.HostingEnvironment);
                    if (observability)
                    {
                        services.ConfigureOpenTelemetryTracerProvider(tracing =>
                            tracing.AddProcessor(new CaptureProcessor(_spans)));
                    }
                })
                .Configure(app => new StartUp(
                        app.ApplicationServices.GetRequiredService<IWebHostEnvironment>(),
                        configuration)
                    .Configure(app)))
            .Build();
        _host.Start();
        _client = _host.GetTestClient();
        return _client;
    }

    private async Task<Activity> WaitForServerSpanAsync()
    {
        for (var i = 0; i < 50; i++)
        {
            lock (_spans)
            {
                var server = _spans.Where(x => x.Kind == ActivityKind.Server).ToList();
                if (server.Count > 0)
                {
                    return Assert.Single(server);
                }
            }

            await Task.Delay(20);
        }

        throw new Xunit.Sdk.XunitException("Серверный спан не записан; спанов всего: " + _spans.Count);
    }

    private static HttpRequestMessage Post(string body, string contentType, string? origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Route)
        {
            Content = new StringContent(body, Encoding.UTF8)
        };
        request.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(contentType);
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        return request;
    }

    private static async Task<string> AssertError(HttpResponseMessage response, string code)
    {
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(code, body.GetProperty("code").GetString());
        var traceId = body.GetProperty("traceId").GetString();
        Assert.False(string.IsNullOrEmpty(traceId));
        return traceId!;
    }

    private sealed class CaptureProcessor(List<Activity> spans) : BaseProcessor<Activity>
    {
        public override void OnEnd(Activity data)
        {
            lock (spans)
            {
                spans.Add(data);
            }
        }
    }
}
