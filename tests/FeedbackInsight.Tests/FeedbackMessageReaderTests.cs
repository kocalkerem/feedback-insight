using FeedbackInsight.Classifier.Worker;

namespace FeedbackInsight.Tests;

// Bodies the handler must dead-letter instead of retrying.
public class FeedbackMessageReaderTests
{
    [Theory]
    [InlineData("not json", "not valid JSON")]
    [InlineData("null", "empty")]
    [InlineData("""{"FeedbackId":"00000000-0000-0000-0000-000000000000","Text":"x","Source":"web"}""", "FeedbackId")]
    [InlineData("""{"FeedbackId":"01a29faa-df9f-779e-8b5b-efc7448e3d01","Text":"  ","Source":"web"}""", "Text is missing")]
    [InlineData("""{"FeedbackId":"01a29faa-df9f-779e-8b5b-efc7448e3d01","Text":"x"}""", "Source is missing")]
    public void Read_RejectsUnprocessableBody(string body, string expectedError)
    {
        var (feedback, error) = FeedbackMessageHandler.Read(BinaryData.FromString(body));

        Assert.Null(feedback);
        Assert.Contains(expectedError, error);
    }

    [Fact]
    public void Read_AcceptsValidBody()
    {
        var body = """{"FeedbackId":"01a29faa-df9f-779e-8b5b-efc7448e3d01","Text":"ok","Source":"web","CustomerRef":null,"ReceivedAt":"2026-12-22T10:00:00+00:00"}""";

        var (feedback, error) = FeedbackMessageHandler.Read(BinaryData.FromString(body));

        Assert.Null(error);
        Assert.Equal("ok", feedback!.Text);
    }
}
