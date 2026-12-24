using System.ClientModel;
using System.ClientModel.Primitives;
using FeedbackInsight.Classifier.Worker;
using FeedbackInsight.Contracts;
using FeedbackInsight.Data;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using OpenAI;

const string GatewayClientName = "llm-gateway";

var builder = Host.CreateApplicationBuilder(args);
builder.AddServiceDefaults();
builder.AddAzureServiceBusClient("messaging");
builder.AddSqlServerDbContext<FeedbackDbContext>("feedbackdb");

builder.Services.AddOptions<LlmOptions>()
    .BindConfiguration(LlmOptions.SectionName)
    .Validate(o => !string.IsNullOrWhiteSpace(o.Model), "Llm:Model is required.")
    .ValidateOnStart();

builder.Services.AddHttpClient(GatewayClientName, http =>
    http.DefaultRequestHeaders.Add(LlmGatewayHeaders.ClientId, builder.Environment.ApplicationName));

// The default 10 s attempt timeout is too short for a model call; the sampling window must stay at least twice the attempt.
builder.Services.Configure<HttpStandardResilienceOptions>($"{GatewayClientName}-standard", resilience =>
{
    resilience.AttemptTimeout.Timeout = TimeSpan.FromSeconds(60);
    resilience.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(120);
    resilience.TotalRequestTimeout.Timeout = TimeSpan.FromMinutes(3);
});

builder.Services.AddSingleton<IChatClient>(services =>
{
    var llm = services.GetRequiredService<IOptions<LlmOptions>>().Value;
    var http = services.GetRequiredService<IHttpClientFactory>().CreateClient(GatewayClientName);
    var openAi = new OpenAIClient(
        // The gateway drops caller credentials and adds its own; the SDK still requires a key.
        new ApiKeyCredential("unused-gateway-authenticates"),
        new OpenAIClientOptions
        {
            Endpoint = new Uri(llm.GatewayUri, "openai/v1"),
            Transport = new HttpClientPipelineTransport(http),
            // Retries already happen in the HttpClient resilience handler; a second layer would multiply them.
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
            NetworkTimeout = Timeout.InfiniteTimeSpan,
        });
    return openAi.GetChatClient(llm.Model).AsIChatClient();
});

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IFeedbackClassifier, LlmFeedbackClassifier>();
builder.Services.AddSingleton<FeedbackMessageHandler>();
builder.Services.AddHostedService<Worker>();

builder.Build().Run();
