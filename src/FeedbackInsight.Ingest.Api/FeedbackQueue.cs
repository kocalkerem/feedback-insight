using Azure.Messaging.ServiceBus;
using FeedbackInsight.Contracts;
using Microsoft.Extensions.Azure;

namespace FeedbackInsight.Ingest.Api;

public static class FeedbackQueue
{
    // The default is 60 s; a send the endpoint gave up on would stay in the background that long.
    private static readonly TimeSpan TryTimeout = TimeSpan.FromSeconds(5);

    public static void AddFeedbackQueue(this IHostApplicationBuilder builder)
    {
        builder.AddAzureServiceBusClient("messaging", configureClientBuilder: client =>
            client.ConfigureOptions(options => options.RetryOptions.TryTimeout = TryTimeout));

        // One sender for the app's lifetime: senders hold an AMQP link and are thread-safe.
        builder.Services.AddSingleton(services =>
            services.GetRequiredService<ServiceBusClient>().CreateSender(QueueNames.FeedbackReceived));
    }
}
