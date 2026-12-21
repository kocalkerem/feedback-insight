using FeedbackInsight.Data;

namespace FeedbackInsight.Classifier.Worker;

// Keyword rules standing in for the LLM until F2.
public sealed class FakeFeedbackClassifier : IFeedbackClassifier
{
    private static readonly string[] NegativeWords = ["bad", "slow", "broken", "refund", "angry", "terrible", "kötü", "yavaş", "bozuk", "iade"];
    private static readonly string[] PositiveWords = ["great", "love", "thanks", "excellent", "fast", "harika", "teşekkür", "mükemmel", "hızlı"];
    private static readonly string[] UrgentWords = ["urgent", "asap", "immediately", "acil", "hemen"];

    private static readonly (string Category, string[] Words)[] Categories =
    [
        ("Billing", ["invoice", "charge", "payment", "refund", "fatura", "ödeme", "iade"]),
        ("Delivery", ["delivery", "shipping", "late", "kargo", "teslimat", "gecikme"]),
        ("Product", ["quality", "broken", "feature", "kalite", "bozuk", "özellik"]),
    ];

    public string Version => "fake-v1";

    public Task<FeedbackClassification> ClassifyAsync(string text, CancellationToken cancellationToken)
    {
        var lower = text.ToLowerInvariant();

        var negative = NegativeWords.Count(lower.Contains);
        var positive = PositiveWords.Count(lower.Contains);
        var sentiment = negative > positive ? Sentiment.Negative
            : positive > negative ? Sentiment.Positive
            : Sentiment.Neutral;

        var category = Categories.FirstOrDefault(c => c.Words.Any(lower.Contains)).Category ?? "General";

        var urgency = UrgentWords.Any(lower.Contains) ? Urgency.High
            : sentiment == Sentiment.Negative ? Urgency.Medium
            : Urgency.Low;

        return Task.FromResult(new FeedbackClassification(sentiment, category, urgency));
    }
}
