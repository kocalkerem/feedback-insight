// Health checks probe the http endpoint: the dev certificate is untrusted on CI runners.
using FeedbackInsight.Contracts;

var builder = DistributedApplication.CreateBuilder(args);

var messaging = builder.AddAzureServiceBus(ResourceNames.Messaging)
    .RunAsEmulator();
messaging.AddServiceBusQueue(ResourceNames.FeedbackQueue, QueueNames.FeedbackReceived)
    .WithProperties(queue =>
    {
        queue.MaxDeliveryCount = 5;
        // Expired messages go to the DLQ instead of being dropped silently.
        queue.DeadLetteringOnMessageExpiration = true;
    });

var sql = builder.AddSqlServer(ResourceNames.Sql);
if (!IsTrue(ResourceNames.EphemeralDataSetting))
{
    sql.WithDataVolume();
}
var feedbackDb = sql.AddDatabase(ResourceNames.FeedbackDb);

var migrations = builder.AddDotnetProject(ResourceNames.Migrations, "../FeedbackInsight.MigrationService")
    .WithReference(feedbackDb)
    .WaitFor(feedbackDb);

var redis = builder.AddRedis(ResourceNames.Redis);

var gateway = builder.AddDotnetProject(ResourceNames.LlmGateway, "../FeedbackInsight.Llm.Gateway")
    .WithReference(redis)
    .WaitFor(redis)
    .WithEnvironment("Gateway__RateLimit__PermitsPerMinute", builder.Configuration[ResourceNames.GatewayPermitsSetting] ?? "60")
    .WithHttpHealthCheck("/health", endpointName: "http");

IResourceBuilder<ParameterResource> llmModel;
if (IsTrue(ResourceNames.FakeLlmSetting))
{
    var stub = builder.AddDotnetProject(ResourceNames.LlmStub, "../FeedbackInsight.Llm.Stub")
        .WithHttpHealthCheck("/health", endpointName: "http");
    gateway
        .WithEnvironment("Gateway__Upstream", stub.GetEndpoint("http"))
        .WithEnvironment("Gateway__UseEntraAuth", "false")
        .WaitFor(stub);
    llmModel = builder.AddParameter(ResourceNames.LlmModel, ResourceNames.StubModel);
}
else
{
    // Values come from appsettings.json (Parameters section); neither is a secret.
    var llmEndpoint = builder.AddParameter(ResourceNames.LlmEndpoint);
    gateway
        .WithEnvironment("Gateway__Upstream", llmEndpoint)
        .WithEnvironment("Gateway__UseEntraAuth", "true");
    llmModel = builder.AddParameter(ResourceNames.LlmModel);
}

var ingestApi = builder.AddDotnetProject(ResourceNames.IngestApi, "../FeedbackInsight.Ingest.Api")
    .WithReference(messaging)
    .WaitFor(messaging)
    .WithHttpHealthCheck("/health", endpointName: "http")
    .WithExternalHttpEndpoints();

builder.AddDotnetProject(ResourceNames.ClassifierWorker, "../FeedbackInsight.Classifier.Worker")
    .WithReference(messaging)
    .WithReference(feedbackDb)
    .WithReference(gateway)
    .WithEnvironment("Llm__Model", llmModel)
    .WaitFor(messaging)
    .WaitFor(gateway)
    .WaitForCompletion(migrations);

builder.AddDotnetProject(ResourceNames.InsightsWeb, "../FeedbackInsight.Insights.Web")
    .WithHttpHealthCheck("/health", endpointName: "http")
    .WithExternalHttpEndpoints()
    .WaitFor(ingestApi);

builder.Build().Run();

bool IsTrue(string setting) =>
    string.Equals(builder.Configuration[setting], "true", StringComparison.OrdinalIgnoreCase);
