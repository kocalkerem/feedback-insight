namespace FeedbackInsight.Llm.Stub;

// Keyword rules that stand in for the model in tests and CI.
internal static class KeywordClassifier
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

    public static (string Sentiment, string Category, string Urgency) Classify(string text)
    {
        var lower = text.ToLowerInvariant();

        var negative = NegativeWords.Count(lower.Contains);
        var positive = PositiveWords.Count(lower.Contains);
        var sentiment = negative > positive ? "Negative"
            : positive > negative ? "Positive"
            : "Neutral";

        var category = Categories.FirstOrDefault(c => c.Words.Any(lower.Contains)).Category ?? "General";

        var urgency = UrgentWords.Any(lower.Contains) ? "High"
            : sentiment == "Negative" ? "Medium"
            : "Low";

        return (sentiment, category, urgency);
    }
}
