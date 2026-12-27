using FeedbackInsight.Contracts;
using Microsoft.Extensions.Http.Resilience;

namespace FeedbackInsight.Classifier.Worker;

public static class LlmGatewayHttpClient
{
    public const string Name = "llm-gateway";

    public static void AddLlmGatewayHttpClient(this IHostApplicationBuilder builder)
    {
        builder.Services.AddHttpClient(Name, http =>
            http.DefaultRequestHeaders.Add(LlmGatewayHeaders.ClientId, builder.Environment.ApplicationName));

        // The default 10 s attempt timeout is too short for a model call; the sampling window must stay at least twice the attempt.
        // ConfigureAll: the handler comes from ServiceDefaults, whose options are not named after this client.
        builder.Services.ConfigureAll<HttpStandardResilienceOptions>(resilience =>
        {
            resilience.AttemptTimeout.Timeout = TimeSpan.FromSeconds(60);
            resilience.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(120);
            resilience.TotalRequestTimeout.Timeout = TimeSpan.FromMinutes(3);
        });
    }
}
