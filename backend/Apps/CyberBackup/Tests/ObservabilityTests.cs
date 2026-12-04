using System.Diagnostics;
using System.Text;
using Api.Observability;
using Api.Observability.ClientTelemetry;
using Application.Observability;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Trace;
using Tests.Support;

namespace Tests;

/// <summary>
/// CB-11: очистка текста телеметрии, нормализация маршрутов, приватность спанов, выборка трасс и бизнес-метрики
/// </summary>
[Collection(MetricsCollection.Name)]
public sealed class ObservabilityTests
{
    [Theory]
    [InlineData("Не найден student@urfu.ru", "Не найден [email]")]
    [InlineData("token eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.c2lnbmF0dXJl end", "token [REDACTED] end")]
    [InlineData("Authorization: Bearer abc.def-ghi", "Authorization: Bearer [REDACTED]")]
    [InlineData("GET http://localhost:5000/public/auth/password/reset/validate?token=s3cret failed",
        "GET http://localhost:5000/public/auth/password/reset/validate failed")]
    [InlineData("at f (http://localhost:5173/src/App.tsx?t=1700000:10:5)", "at f (http://localhost:5173/src/App.tsx:10:5)")]
    [InlineData("fetch /public/api/v1/users?search=ivanov#frag", "fetch /public/api/v1/users")]
    public void Redaction_removes_personal_data_tokens_and_query_strings(string input, string expected)
    {
        Assert.Equal(expected, TelemetryRedaction.Clean(input, 500));
    }

    [Fact]
    public void Redaction_flattens_control_characters_and_truncates()
    {
        var cleaned = TelemetryRedaction.Clean("line1\r\nline2\u0007\tend" + new string('x', 400), 20);

        Assert.DoesNotContain('\n', cleaned);
        Assert.DoesNotContain('\u0007', cleaned);
        Assert.StartsWith("line1 | line2  end", cleaned);
        Assert.Equal(21, cleaned.Length);
        Assert.EndsWith("…", cleaned);
        Assert.Equal("", TelemetryRedaction.Clean(null, 10));
    }

    [Theory]
    [InlineData("/labs/3fa85f64-5717-4562-b3fc-2c963f66afa6/report?tab=1", "/labs/:id/report")]
    [InlineData("/labs/42", "/labs/:id")]
    [InlineData("/Questions/abc#x", "/questions/abc")]
    [InlineData("/reset-password", "/reset-password")]
    [InlineData("/user/ivan petrov", "/user/:id")]
    [InlineData("/profile/aGVsbG8td29ybGQtdGhpcy1pcy1sb25n", "/profile/:id")]
    [InlineData("javascript:alert(1)", "unknown")]
    [InlineData("", "unknown")]
    [InlineData(null, "unknown")]
    public void Route_is_normalized_without_query_and_identifiers(string? route, string expected)
    {
        Assert.Equal(expected, ClientTelemetryRecorder.NormalizeRoute(route));
    }

    [Theory]
    [InlineData("1.4.0+abc123", "1.4.0+abc123")]
    [InlineData("dev", "dev")]
    [InlineData("<script>", "unknown")]
    [InlineData(null, "unknown")]
    public void Release_accepts_only_safe_values(string? release, string expected)
    {
        Assert.Equal(expected, ClientTelemetryRecorder.NormalizeRelease(release));
    }

    [Fact]
    public void Parse_rejects_wrong_shape_and_too_many_events()
    {
        Assert.Null(ClientTelemetryRecorder.Parse("not json"u8));
        Assert.Null(ClientTelemetryRecorder.Parse("""{"events":[]}"""u8));
        Assert.Null(ClientTelemetryRecorder.Parse("""{"events":[{"type":"vital","value":"1"}]}"""u8));
        var tooMany = "{\"events\":[" + string.Join(',', Enumerable.Repeat("""{"type":"error"}""", 21)) + "]}";
        Assert.Null(ClientTelemetryRecorder.Parse(Encoding.UTF8.GetBytes(tooMany)));
        Assert.NotNull(ClientTelemetryRecorder.Parse("""{"release":"1","events":[{"type":"error","message":"x"}]}"""u8));
    }

    [Fact]
    public void Recorder_logs_cleaned_errors_and_rates_vitals_on_the_server()
    {
        using var metrics = new MetricCapture();
        var logs = new CapturingLoggerFactory();
        var recorder = new ClientTelemetryRecorder(logs);
        var batch = ClientTelemetryRecorder.Parse("""
            {"release":"1.0.0","events":[
              {"type":"error","source":"unhandledrejection","route":"/labs/42?x=1",
               "message":"Ошибка для ivan@urfu.ru\nподдельная строка","stack":"at a (http://h/app.js?token=t:1:2)"},
              {"type":"vital","name":"LCP","value":3100,"route":"/labs"},
              {"type":"vital","name":"CLS","value":0.02},
              {"type":"vital","name":"INP","value":-5},
              {"type":"vital","name":"TTFB","value":10},
              {"type":"other"}
            ]}
            """u8)!;

        Assert.Equal(3, recorder.Record(batch));

        var entry = Assert.Single(logs.Entries, x => x.Level == LogLevel.Warning);
        Assert.Equal("Api.ClientTelemetry", entry.Category);
        Assert.Contains("/labs/:id", entry.Message);
        Assert.Contains("[email]", entry.Message);
        Assert.DoesNotContain("ivan@urfu.ru", entry.Message);
        Assert.DoesNotContain("token=t", entry.Message);
        Assert.DoesNotContain('\n', entry.Message);
        Assert.Equal(1, metrics.Sum("cyber.client.errors", "source", "unhandledrejection"));
        Assert.Equal(3100, metrics.Sum("cyber.client.web_vitals.lcp", "rating", "needs-improvement"));
        Assert.Equal(0.02, metrics.Sum("cyber.client.web_vitals.cls", "rating", "good"));
        Assert.Empty(metrics.Of("cyber.client.web_vitals.inp"));
    }

    [Fact]
    public void Privacy_processor_drops_identifying_attributes_and_cleans_error_description()
    {
        using var source = new ActivitySource("Tests.Observability");
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == source.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded
        };
        ActivitySource.AddActivityListener(listener);
        using var activity = source.StartActivity("GET /x", ActivityKind.Server)!;
        activity.SetTag("client.address", "10.0.0.7");
        activity.SetTag("user_agent.original", "Mozilla");
        activity.SetTag("url.query", "?token=abc");
        activity.SetTag("url.full", "http://minio:9000/bucket/key?X-Amz-Signature=s");
        activity.SetTag("http.request.header.cookie", "refresh_token=abc");
        activity.SetTag("http.route", "api/v1/laboratories/{id}");
        activity.SetStatus(ActivityStatusCode.Error, "failed for ivan@urfu.ru");

        new TelemetryPrivacyProcessor().OnEnd(activity);

        Assert.Null(activity.GetTagItem("client.address"));
        Assert.Null(activity.GetTagItem("user_agent.original"));
        Assert.Null(activity.GetTagItem("url.query"));
        Assert.Null(activity.GetTagItem("http.request.header.cookie"));
        Assert.Equal("http://minio:9000/bucket/key", activity.GetTagItem("url.full"));
        Assert.Equal("api/v1/laboratories/{id}", activity.GetTagItem("http.route"));
        Assert.Equal("failed for [email]", activity.StatusDescription);
    }

    [Fact]
    public void Sampler_drops_root_client_spans_of_background_work_and_keeps_requests()
    {
        var sampler = new BackgroundNoiseSampler(1.0);
        var traceId = ActivityTraceId.CreateRandom();
        var sampledParent = new ActivityContext(traceId, ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded);

        Assert.Equal(SamplingDecision.Drop, sampler.ShouldSample(
            new SamplingParameters(default, traceId, "SELECT", ActivityKind.Client)).Decision);
        Assert.Equal(SamplingDecision.RecordAndSample, sampler.ShouldSample(
            new SamplingParameters(default, traceId, "GET", ActivityKind.Server)).Decision);
        Assert.Equal(SamplingDecision.RecordAndSample, sampler.ShouldSample(
            new SamplingParameters(sampledParent, traceId, "SELECT", ActivityKind.Client)).Decision);
        Assert.Equal(SamplingDecision.Drop, new BackgroundNoiseSampler(0).ShouldSample(
            new SamplingParameters(default, traceId, "GET", ActivityKind.Server)).Decision);
    }

    [Fact]
    public async Task Health_publisher_turns_readiness_report_into_gauges()
    {
        using var metrics = new MetricCapture();
        var publisher = new HealthMetricsPublisher();
        var report = new HealthReport(new Dictionary<string, HealthReportEntry>
        {
            ["postgres"] = new(HealthStatus.Healthy, null, TimeSpan.FromMilliseconds(12), null, null),
            ["minio"] = new(HealthStatus.Unhealthy, "down", TimeSpan.FromSeconds(4), null, null)
        }, TimeSpan.FromSeconds(4));

        await publisher.PublishAsync(report, default);
        metrics.Observe();

        Assert.Equal(1.0, publisher.StatusOf("postgres"));
        Assert.Equal(0.0, publisher.StatusOf("minio"));
        Assert.Contains(metrics.Of("cyber.health.status"), x => Equals(x.Tags["check"], "minio") && x.Value == 0);
        Assert.Contains(metrics.Of("cyber.health.status"), x => Equals(x.Tags["check"], "postgres") && x.Value == 1);
    }
}
