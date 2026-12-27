using System.Text.Json;
using Azure.Messaging.ServiceBus;
using FeedbackInsight.Contracts;
using FeedbackInsight.Data;
using FeedbackInsight.Data.Configurations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace FeedbackInsight.Classifier.Worker;

// Settles each message itself: complete after the row is saved, dead-letter what can never be processed,
// stop receiving on an outage, and let any other exception propagate so the processor abandons the message for a retry.
public sealed class FeedbackMessageHandler(
    IServiceScopeFactory scopeFactory,
    IFeedbackClassifier classifier,
    OutageDetector outageDetector,
    TimeProvider timeProvider,
    ILogger<FeedbackMessageHandler> logger)
{
    public const string InvalidBodyReason = "InvalidBody";

    // SQL Server error numbers for a primary key or unique index violation.
    private const int UniqueConstraintViolation = 2627;
    private const int UniqueIndexViolation = 2601;

    public async Task HandleAsync(ProcessMessageEventArgs args)
    {
        var message = args.Message;
        var cancellationToken = args.CancellationToken;

        var (feedback, error) = Read(message.Body);
        if (feedback is null)
        {
            // Retrying cannot fix a bad body, so it goes straight to the DLQ.
            logger.LogWarning("Dead-lettering message {MessageId}: {Error}", message.MessageId, error);
            await args.DeadLetterMessageAsync(message, InvalidBodyReason, error, cancellationToken);
            return;
        }

        try
        {
            await ProcessAsync(args, feedback, cancellationToken);
            outageDetector.ReportSuccess();
        }
        catch (Exception ex) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation("Receiving stopped ({Reason}); releasing feedback {FeedbackId}.", ex.GetType().Name, feedback.FeedbackId);
            await ReleaseAsync(args);
        }
        catch (Exception ex)
        {
            if (!outageDetector.ReportFailure(feedback.FeedbackId, ex))
            {
                throw;
            }

            logger.LogWarning(ex, "Outage; holding feedback {FeedbackId} until receiving stops.", feedback.FeedbackId);
            // Released earlier, the queue would hand the message straight back and burn another delivery.
            await UntilReceivingStopsAsync(cancellationToken);
            await ReleaseAsync(args);
        }
    }

    // The processor does not abandon cancelled work; without this the message stays locked until the lock expires.
    private static Task ReleaseAsync(ProcessMessageEventArgs args) =>
        args.AbandonMessageAsync(args.Message, cancellationToken: CancellationToken.None);

    private static async Task UntilReceivingStopsAsync(CancellationToken receiving)
    {
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var registration = receiving.Register(() => stopped.TrySetResult());
        await stopped.Task;
    }

    private async Task ProcessAsync(ProcessMessageEventArgs args, FeedbackReceived feedback, CancellationToken cancellationToken)
    {
        var message = args.Message;

        // The handler is a singleton and runs messages in parallel; each message gets its own DbContext.
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<FeedbackDbContext>();

        // Skip the paid LLM call for a redelivery we already stored; the key check below still covers races.
        if (await dbContext.Feedback.AnyAsync(f => f.Id == feedback.FeedbackId, cancellationToken))
        {
            logger.LogInformation("Feedback {FeedbackId} is already stored; completing without classifying.",
                feedback.FeedbackId);
            await args.CompleteMessageAsync(message, cancellationToken);
            return;
        }

        var classification = await classifier.ClassifyAsync(feedback.Text, cancellationToken);

        dbContext.Feedback.Add(new Feedback
        {
            Id = feedback.FeedbackId,
            Text = feedback.Text,
            Source = feedback.Source,
            CustomerRef = feedback.CustomerRef,
            Sentiment = classification.Sentiment,
            Category = classification.Category,
            Urgency = classification.Urgency,
            ClassifierVersion = classifier.Version,
            ReceivedAt = feedback.ReceivedAt,
            ProcessedAt = timeProvider.GetUtcNow(),
        });

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsDuplicateKey(ex))
        {
            // A redelivery of a message we already stored: nothing left to do but complete it.
            logger.LogInformation("Feedback {FeedbackId} is already stored; completing the redelivered message.",
                feedback.FeedbackId);
        }

        await args.CompleteMessageAsync(message, cancellationToken);
    }

    internal static (FeedbackReceived? Feedback, string? Error) Read(BinaryData body)
    {
        FeedbackReceived? feedback;
        try
        {
            feedback = body.ToObjectFromJson<FeedbackReceived>();
        }
        catch (JsonException ex)
        {
            return (null, $"Body is not valid JSON: {ex.Message}");
        }

        // The serializer does not enforce non-nullable properties, so check what the database requires.
        var error = feedback switch
        {
            null => "Body is empty.",
            { FeedbackId: var id } when id == Guid.Empty => "FeedbackId is missing.",
            { Text: var text } when string.IsNullOrWhiteSpace(text) => "Text is missing.",
            { Text.Length: > FeedbackConfiguration.MaxTextLength } => "Text is too long.",
            { Source: var source } when string.IsNullOrWhiteSpace(source) => "Source is missing.",
            { Source.Length: > FeedbackConfiguration.MaxSourceLength } => "Source is too long.",
            { CustomerRef.Length: > FeedbackConfiguration.MaxCustomerRefLength } => "CustomerRef is too long.",
            _ => null,
        };

        return error is null ? (feedback, null) : (null, error);
    }

    private static bool IsDuplicateKey(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: UniqueConstraintViolation or UniqueIndexViolation };
}
