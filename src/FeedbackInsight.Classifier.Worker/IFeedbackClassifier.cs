using FeedbackInsight.Data;

namespace FeedbackInsight.Classifier.Worker;

public interface IFeedbackClassifier
{
    string Version { get; }

    Task<FeedbackClassification> ClassifyAsync(string text, CancellationToken cancellationToken);
}

public sealed record FeedbackClassification(Sentiment Sentiment, string Category, Urgency Urgency);
