var builder = DistributedApplication.CreateBuilder(args);

var gateway = builder.AddDotnetProject(ResourceNames.LlmGateway, "../FeedbackInsight.Llm.Gateway")
    .WithHttpHealthCheck("/health");

var ingestApi = builder.AddDotnetProject(ResourceNames.IngestApi, "../FeedbackInsight.Ingest.Api")
    .WithHttpHealthCheck("/health")
    .WithExternalHttpEndpoints();

builder.AddDotnetProject(ResourceNames.ClassifierWorker, "../FeedbackInsight.Classifier.Worker")
    .WithReference(gateway)
    .WaitFor(gateway);

builder.AddDotnetProject(ResourceNames.InsightsWeb, "../FeedbackInsight.Insights.Web")
    .WithHttpHealthCheck("/health")
    .WithExternalHttpEndpoints()
    .WaitFor(ingestApi);

builder.Build().Run();
