using FeedbackInsight.Data;
using Microsoft.EntityFrameworkCore;

namespace FeedbackInsight.Tests;

// End to end: POST to the API, then wait for the worker to store the row in SQL.
[Collection(AppHostCollection.Name)]
public class FeedbackPipelineTests(AppHostFixture fixture)
{
    [Fact]
    public async Task PostedFeedback_IsClassifiedAndStored()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var api = await fixture.CreateApiClientAsync(cancellationToken);

        var feedbackId = await api.PostFeedbackAsync("Delivery was late, urgent!", idempotencyKey: null, cancellationToken);

        await using var db = await fixture.CreateDbContextAsync(cancellationToken);
        var stored = await db.WaitForFeedbackAsync(feedbackId, cancellationToken);

        Assert.Equal("Delivery", stored.Category);
        Assert.Equal(Urgency.High, stored.Urgency);
        Assert.Equal($"llm-{ResourceNames.StubModel}-v1", stored.ClassifierVersion);
    }

    [Fact]
    public async Task RepeatedIdempotencyKey_StoresOneRow()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var api = await fixture.CreateApiClientAsync(cancellationToken);
        var key = Guid.NewGuid();

        var first = await api.PostFeedbackAsync("Invoice charged twice", key, cancellationToken);
        var second = await api.PostFeedbackAsync("Invoice charged twice", key, cancellationToken);

        Assert.Equal(key, first);
        Assert.Equal(key, second);

        await using var db = await fixture.CreateDbContextAsync(cancellationToken);
        await db.WaitForFeedbackAsync(key, cancellationToken);

        // Give the second message time to be handled; a failing duplicate path would not add a row either,
        // but it would surface in the worker's error logs.
        await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
        Assert.Equal(1, await db.Feedback.CountAsync(f => f.Id == key, cancellationToken));
    }
}
