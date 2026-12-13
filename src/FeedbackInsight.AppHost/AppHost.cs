// Health checks probe the http endpoint: the dev certificate is untrusted on CI runners.
var builder = DistributedApplication.CreateBuilder(args);

var gateway = builder.AddDotnetProject(ResourceNames.LlmGateway, "../FeedbackInsight.Llm.Gateway")
    .WithHttpHealthCheck("/health", endpointName: "http");

var ingestApi = builder.AddDotnetProject(ResourceNames.IngestApi, "../FeedbackInsight.Ingest.Api")
    .WithHttpHealthCheck("/health", endpointName: "http")
    .WithExternalHttpEndpoints();

builder.AddDotnetProject(ResourceNames.ClassifierWorker, "../FeedbackInsight.Classifier.Worker")
    .WithReference(gateway)
    .WaitFor(gateway);

builder.AddDotnetProject(ResourceNames.InsightsWeb, "../FeedbackInsight.Insights.Web")
    .WithHttpHealthCheck("/health", endpointName: "http")
    .WithExternalHttpEndpoints()
    .WaitFor(ingestApi);

builder.Build().Run();
