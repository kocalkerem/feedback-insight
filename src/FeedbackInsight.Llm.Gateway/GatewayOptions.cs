namespace FeedbackInsight.Llm.Gateway;

public sealed class GatewayOptions
{
    public const string SectionName = "Gateway";

    // Azure OpenAI resource endpoint, or the stub in tests.
    public Uri? Upstream { get; set; }

    // Adds an Entra ID token for Azure OpenAI; off for the stub.
    public bool UseEntraAuth { get; set; }

    public RateLimitOptions RateLimit { get; set; } = new();

    public CacheOptions Cache { get; set; } = new();
}

public sealed class RateLimitOptions
{
    public int PermitsPerMinute { get; set; } = 60;
}

public sealed class CacheOptions
{
    public TimeSpan TimeToLive { get; set; } = TimeSpan.FromHours(24);
}
