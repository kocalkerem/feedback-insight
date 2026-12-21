using Azure.Messaging.ServiceBus;
using FeedbackInsight.Contracts;
using FeedbackInsight.Data;
using Microsoft.EntityFrameworkCore;

namespace FeedbackInsight.Classifier.Worker;

// Handles one queue message. Written together in F1; see the steps in HandleAsync.
public sealed class FeedbackMessageHandler(
    IServiceScopeFactory scopeFactory,
    IFeedbackClassifier classifier,
    TimeProvider timeProvider,
    ILogger<FeedbackMessageHandler> logger)
{
    public Task HandleAsync(ProcessMessageEventArgs args)
    {
        // 1. Read args.Message.Body as FeedbackReceived; unreadable -> dead-letter.
        // 2. Classify the text.
        // 3. Save a Feedback row in its own scope; an existing Id means a redelivery.
        // 4. Complete the message only after the save succeeded.
        throw new NotImplementedException("Written together in F1.");
    }
}
