namespace FeedbackInsight.Contracts;

public static class LlmGatewayHeaders
{
    // Caller identity for per-client rate limits and metrics.
    public const string ClientId = "X-Client-Id";

    // HIT or MISS on responses from the gateway's response cache.
    public const string Cache = "X-Cache";
}
