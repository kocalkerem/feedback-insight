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
if (!string.Equals(builder.Configuration[ResourceNames.EphemeralDataSetting], "true", StringComparison.OrdinalIgnoreCase))
{
    sql.WithDataVolume();
}
var feedbackDb = sql.AddDatabase(ResourceNames.FeedbackDb);

var migrations = builder.AddDotnetProject(ResourceNames.Migrations, "../FeedbackInsight.MigrationService")
    .WithReference(feedbackDb)
    .WaitFor(feedbackDb);

var gateway = builder.AddDotnetProject(ResourceNames.LlmGateway, "../FeedbackInsight.Llm.Gateway")
    .WithHttpHealthCheck("/health", endpointName: "http");

var ingestApi = builder.AddDotnetProject(ResourceNames.IngestApi, "../FeedbackInsight.Ingest.Api")
    .WithReference(messaging)
    .WaitFor(messaging)
    .WithHttpHealthCheck("/health", endpointName: "http")
    .WithExternalHttpEndpoints();

builder.AddDotnetProject(ResourceNames.ClassifierWorker, "../FeedbackInsight.Classifier.Worker")
    .WithReference(messaging)
    .WithReference(feedbackDb)
    .WithReference(gateway)
    .WaitFor(messaging)
    .WaitFor(gateway)
    .WaitForCompletion(migrations);

builder.AddDotnetProject(ResourceNames.InsightsWeb, "../FeedbackInsight.Insights.Web")
    .WithHttpHealthCheck("/health", endpointName: "http")
    .WithExternalHttpEndpoints()
    .WaitFor(ingestApi);

builder.Build().Run();
