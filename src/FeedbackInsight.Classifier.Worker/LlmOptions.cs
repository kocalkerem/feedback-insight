namespace FeedbackInsight.Classifier.Worker;

public sealed class LlmOptions
{
    public const string SectionName = "Llm";

    // Gateway base address; resolved by service discovery.
    public Uri GatewayUri { get; set; } = new("https+http://llm-gateway");

    // Azure OpenAI deployment name, or "stub" in tests.
    public string Model { get; set; } = string.Empty;
}
