namespace FeedbackInsight.Contracts;

// Queue message from Ingest.Api to Classifier.Worker.
public sealed record FeedbackReceived(
    Guid FeedbackId,
    string Text,
    string Source,
    string? CustomerRef,
    DateTimeOffset ReceivedAt);
