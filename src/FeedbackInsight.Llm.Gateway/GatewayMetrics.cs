using System.Diagnostics.Metrics;

namespace FeedbackInsight.Llm.Gateway;

public sealed class GatewayMetrics
{
    public const string MeterName = "FeedbackInsight.Llm.Gateway";

    private readonly Counter<long> _tokens;
    private readonly Counter<long> _cacheRequests;
    private readonly Counter<long> _rateLimited;

    public GatewayMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);
        _tokens = meter.CreateCounter<long>("llm.tokens", "{token}", "Tokens billed by the upstream model.");
        _cacheRequests = meter.CreateCounter<long>("llm.cache.requests", "{request}", "Proxied requests by cache result.");
        _rateLimited = meter.CreateCounter<long>("llm.ratelimit.rejections", "{request}", "Requests rejected with 429.");
    }

    public void RecordTokens(string clientId, LlmUsage usage)
    {
        _tokens.Add(usage.PromptTokens, Tags(clientId, usage.Model, "prompt"));
        _tokens.Add(usage.CompletionTokens, Tags(clientId, usage.Model, "completion"));
    }

    public void RecordCache(string clientId, bool hit) =>
        _cacheRequests.Add(1, new("client", clientId), new("result", hit ? "hit" : "miss"));

    public void RecordRateLimited(string clientId) =>
        _rateLimited.Add(1, new KeyValuePair<string, object?>("client", clientId));

    private static KeyValuePair<string, object?>[] Tags(string clientId, string model, string kind) =>
        [new("client", clientId), new("model", model), new("kind", kind)];
}
