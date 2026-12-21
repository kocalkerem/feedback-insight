using Azure.Messaging.ServiceBus;
using FeedbackInsight.Contracts;

namespace FeedbackInsight.Classifier.Worker;

// Owns the Service Bus processor: starts it on host start, drains it on shutdown.
public class Worker(
    ServiceBusClient client,
    FeedbackMessageHandler handler,
    ILogger<Worker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using var processor = client.CreateProcessor(QueueNames.FeedbackReceived, new ServiceBusProcessorOptions
        {
            // PeekLock: the message stays on the queue, locked, until we complete or abandon it.
            ReceiveMode = ServiceBusReceiveMode.PeekLock,
            // We settle each message ourselves, after the database write.
            AutoCompleteMessages = false,
            MaxConcurrentCalls = 4,
        });

        processor.ProcessMessageAsync += handler.HandleAsync;
        processor.ProcessErrorAsync += args =>
        {
            logger.LogError(args.Exception, "Service Bus error ({ErrorSource}) on {EntityPath}.",
                args.ErrorSource, args.EntityPath);
            return Task.CompletedTask;
        };

        await processor.StartProcessingAsync(stoppingToken);
        logger.LogInformation("Listening on queue {Queue}.", QueueNames.FeedbackReceived);

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown; stop below lets in-flight messages finish.
        }

        await processor.StopProcessingAsync(CancellationToken.None);
    }
}
