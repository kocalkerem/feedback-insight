using FeedbackInsight.Classifier.Worker;
using FeedbackInsight.Data;

namespace FeedbackInsight.Tests;

public class LlmClassificationParseTests
{
    [Fact]
    public void Parse_AcceptsSchemaReply_CaseInsensitive()
    {
        var result = LlmFeedbackClassifier.Parse("""{"sentiment":"negative","category":"delivery","urgency":"High"}""");

        Assert.Equal(new FeedbackClassification(Sentiment.Negative, "Delivery", Urgency.High), result);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""{"category":"Billing","urgency":"Low"}""")]
    [InlineData("""{"sentiment":"Angry","category":"Billing","urgency":"Low"}""")]
    [InlineData("""{"sentiment":"1","category":"Billing","urgency":"Low"}""")]
    [InlineData("""{"sentiment":"Neutral","category":"Shipping","urgency":"Low"}""")]
    [InlineData("""{"sentiment":"Neutral","category":"Billing","urgency":"Critical"}""")]
    public void Parse_RejectsReplyOutsideSchema(string reply)
    {
        Assert.Throws<InvalidDataException>(() => LlmFeedbackClassifier.Parse(reply));
    }
}
