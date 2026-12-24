// Shared with the test project so resource names are not retyped.
public static class ResourceNames
{
    public const string IngestApi = "ingest-api";
    public const string LlmGateway = "llm-gateway";
    public const string ClassifierWorker = "classifier-worker";
    public const string InsightsWeb = "insights-web";
    public const string Messaging = "messaging";
    public const string FeedbackQueue = "feedback-queue";
    public const string Sql = "sql";
    public const string FeedbackDb = "feedbackdb";
    public const string Migrations = "migrations";
    public const string Redis = "redis";
    public const string LlmStub = "llm-stub";
    public const string LlmEndpoint = "llm-endpoint";
    public const string LlmModel = "llm-model";

    // Set to true (e.g. by tests) to start SQL Server without a persistent data volume.
    public const string EphemeralDataSetting = "FeedbackInsight:EphemeralData";

    // Set to true (e.g. by tests and CI) to route the gateway to the local stub instead of Azure OpenAI.
    public const string FakeLlmSetting = "FeedbackInsight:FakeLlm";

    // Requests per minute per client at the gateway.
    public const string GatewayPermitsSetting = "FeedbackInsight:GatewayPermitsPerMinute";

    public const string StubModel = "stub";
}
