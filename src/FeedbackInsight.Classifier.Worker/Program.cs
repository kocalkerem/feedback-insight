using System.ClientModel;
using System.ClientModel.Primitives;
using FeedbackInsight.Classifier.Worker;
using FeedbackInsight.Data;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OpenAI;

var builder = Host.CreateApplicationBuilder(args);
builder.AddServiceDefaults();
builder.AddAzureServiceBusClient("messaging");
builder.AddSqlServerDbContext<FeedbackDbContext>("feedbackdb");

builder.Services.AddOptions<LlmOptions>()
    .BindConfiguration(LlmOptions.SectionName)
    .Validate(o => !string.IsNullOrWhiteSpace(o.Model), "Llm:Model is required.")
    .ValidateOnStart();

builder.AddLlmGatewayHttpClient();

builder.Services.AddSingleton<IChatClient>(services =>
{
    var llm = services.GetRequiredService<IOptions<LlmOptions>>().Value;
    var http = services.GetRequiredService<IHttpClientFactory>().CreateClient(LlmGatewayHttpClient.Name);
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
builder.Services.AddSingleton<OutageDetector>();
// SQL first: it is the free check.
builder.Services.AddSingleton<IDependencyCheck, SqlCheck>();
builder.Services.AddSingleton<IDependencyCheck, LlmCheck>();
builder.Services.AddSingleton<RecoveryProbe>();
builder.Services.AddSingleton<FeedbackMessageHandler>();
builder.Services.AddHostedService<Worker>();

builder.Build().Run();
