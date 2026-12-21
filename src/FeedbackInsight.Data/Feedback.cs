namespace FeedbackInsight.Data;

public class Feedback
{
    public Guid Id { get; set; }
    public required string Text { get; set; }
    public required string Source { get; set; }
    public string? CustomerRef { get; set; }
    public Sentiment Sentiment { get; set; }
    public required string Category { get; set; }
    public Urgency Urgency { get; set; }
    public required string ClassifierVersion { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset ProcessedAt { get; set; }
}

public enum Sentiment { Negative, Neutral, Positive }

public enum Urgency { Low, Medium, High }
