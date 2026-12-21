using Azure.Messaging.ServiceBus;
using FeedbackInsight.Contracts;
using FeedbackInsight.Ingest.Api;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddAzureServiceBusClient("messaging");

// One sender for the app's lifetime: senders hold an AMQP link and are thread-safe.
builder.Services.AddSingleton(sp =>
    sp.GetRequiredService<ServiceBusClient>().CreateSender(QueueNames.FeedbackReceived));
builder.Services.AddSingleton(TimeProvider.System);

var app = builder.Build();
app.MapDefaultEndpoints();

app.MapGet("/", () => "FeedbackInsight.Ingest.Api");
app.MapFeedbackEndpoints();

app.Run();
