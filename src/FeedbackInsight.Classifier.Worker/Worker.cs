using Azure.Messaging.ServiceBus;
using FeedbackInsight.Contracts;

namespace FeedbackInsight.Classifier.Worker;

// Owns the Service Bus processor: starts it on host start, pauses it while the LLM or SQL is down, stops it on shutdown.
public class Worker(
    ServiceBusClient client,
    FeedbackMessageHandler handler,
    OutageDetector outageDetector,
    RecoveryProbe recoveryProbe,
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

        try
        {
            while (true)
            {
                await processor.StartProcessingAsync(stoppingToken);
                logger.LogInformation("Listening on queue {Queue}.", QueueNames.FeedbackReceived);

                await outageDetector.OutageDetected.WaitAsync(stoppingToken);

                // Stops receiving, cancels in-flight handlers (their messages go back to the queue) and waits for them.
                await processor.StopProcessingAsync(CancellationToken.None);
                logger.LogWarning("Outage: stopped receiving; messages wait in the queue.");

                await recoveryProbe.WaitUntilAvailableAsync(outageDetector.ResumesWithoutSuccess, stoppingToken);
                outageDetector.Reset();
                logger.LogInformation("Dependencies are available again.");
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown; stop below releases in-flight messages.
        }

        await processor.StopProcessingAsync(CancellationToken.None);
    }
}
