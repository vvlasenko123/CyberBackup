using System.Diagnostics;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace Api.Observability;

/// <summary>
/// CB-11: перед экспортом убирает из спанов атрибуты, по которым можно узнать человека или украсть сессию:
/// адрес клиента, User-Agent, query string, заголовки, значения параметров SQL; описание ошибки очищается
/// от адресов почты и токенов (<see cref="TelemetryRedaction"/>). События спана неизменяемы, поэтому исключения
/// в них не пишутся: <c>RecordException = false</c> у ASP.NET Core и HttpClient, а Npgsql без
/// <c>Include Error Detail</c> не кладёт в текст ошибки значения строк (подробности — backend/docs/OBSERVABILITY.md)
/// </summary>
public sealed class TelemetryPrivacyProcessor : BaseProcessor<Activity>
{
    private static readonly string[] RemovedTags =
    [
        "client.address", "client.port", "network.peer.address", "network.peer.port",
        "user_agent.original", "http.user_agent", "url.query", "http.url", "http.target",
        "enduser.id", "enduser.role", "user.email", "user.id"
    ];

    private static readonly string[] RemovedTagPrefixes =
    [
        "http.request.header.", "http.response.header.", "db.query.parameter.", "db.operation.parameter."
    ];

    /// <inheritdoc />
    public override void OnEnd(Activity activity)
    {
        foreach (var tag in RemovedTags)
        {
            if (activity.GetTagItem(tag) is not null)
            {
                activity.SetTag(tag, null);
            }
        }

        List<string>? prefixed = null;
        foreach (var tag in activity.TagObjects)
        {
            if (RemovedTagPrefixes.Any(prefix => tag.Key.StartsWith(prefix, StringComparison.Ordinal)))
            {
                (prefixed ??= []).Add(tag.Key);
            }
        }

        prefixed?.ForEach(key => activity.SetTag(key, null));

        if (activity.GetTagItem("url.full") is string full)
        {
            activity.SetTag("url.full", StripQuery(full));
        }

        if (activity.Status == ActivityStatusCode.Error && activity.StatusDescription is { Length: > 0 } description)
        {
            activity.SetStatus(ActivityStatusCode.Error, TelemetryRedaction.Clean(description, 300));
        }
    }

    private static string StripQuery(string url)
    {
        var index = url.IndexOfAny(['?', '#']);
        return index < 0 ? url : url[..index];
    }
}

/// <summary>
/// CB-11: решает, записывать ли спан. Корневые клиентские спаны (SQL и HTTP фоновых задач без входящего запроса:
/// опрос очереди писем, проверки готовности) не записываются — иначе они забивают хранилище трасс шумом.
/// Остальное — по родителю, корневые запросы — с долей <c>TraceSampleRatio</c>
/// </summary>
public sealed class BackgroundNoiseSampler : Sampler
{
    private readonly Sampler _inner;

    /// <summary>Создать выборку с долей <paramref name="ratio"/> для новых трасс</summary>
    public BackgroundNoiseSampler(double ratio)
    {
        _inner = new ParentBasedSampler(new TraceIdRatioBasedSampler(ratio));
        Description = $"BackgroundNoiseSampler({ratio})";
    }

    /// <inheritdoc />
    public override SamplingResult ShouldSample(in SamplingParameters samplingParameters)
    {
        if (samplingParameters.ParentContext.TraceId == default
            && samplingParameters.Kind == ActivityKind.Client)
        {
            return new SamplingResult(SamplingDecision.Drop);
        }

        return _inner.ShouldSample(samplingParameters);
    }
}
