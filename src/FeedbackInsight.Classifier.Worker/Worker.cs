namespace FeedbackInsight.Classifier.Worker;

// Placeholder until the Service Bus consumer arrives in F1.
public class Worker(ILogger<Worker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Classifier worker started; no queue consumer yet.");
        await Task.Delay(Timeout.Infinite, stoppingToken);
    }
}
