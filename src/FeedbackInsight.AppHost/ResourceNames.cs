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

    // Set to true (e.g. by tests) to start SQL Server without a persistent data volume.
    public const string EphemeralDataSetting = "FeedbackInsight:EphemeralData";
}
