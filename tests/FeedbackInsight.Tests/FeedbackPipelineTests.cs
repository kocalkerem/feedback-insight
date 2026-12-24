using System.Net.Http.Json;
using FeedbackInsight.Data;
using Microsoft.EntityFrameworkCore;

namespace FeedbackInsight.Tests;

// End to end: POST to the API, then wait for the worker to store the row in SQL.
[Collection(AppHostCollection.Name)]
public class FeedbackPipelineTests(AppHostFixture fixture)
{
    private static readonly TimeSpan ProcessingTimeout = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task PostedFeedback_IsClassifiedAndStored()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var api = await CreateApiClientAsync(cancellationToken);

        var feedbackId = await PostAsync(api, "Delivery was late, urgent!", idempotencyKey: null, cancellationToken);

        await using var db = await CreateDbContextAsync(cancellationToken);
        var stored = await WaitForFeedbackAsync(db, feedbackId, cancellationToken);

        Assert.Equal("Delivery", stored.Category);
        Assert.Equal(Urgency.High, stored.Urgency);
        Assert.Equal($"llm-{ResourceNames.StubModel}-v1", stored.ClassifierVersion);
    }

    [Fact]
    public async Task RepeatedIdempotencyKey_StoresOneRow()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var api = await CreateApiClientAsync(cancellationToken);
        var key = Guid.NewGuid();

        var first = await PostAsync(api, "Invoice charged twice", key, cancellationToken);
        var second = await PostAsync(api, "Invoice charged twice", key, cancellationToken);

        Assert.Equal(key, first);
        Assert.Equal(key, second);

        await using var db = await CreateDbContextAsync(cancellationToken);
        await WaitForFeedbackAsync(db, key, cancellationToken);

        // Give the second message time to be handled; a failing duplicate path would not add a row either,
        // but it would surface in the worker's error logs.
        await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
        Assert.Equal(1, await db.Feedback.CountAsync(f => f.Id == key, cancellationToken));
    }

    private async Task<HttpClient> CreateApiClientAsync(CancellationToken cancellationToken)
    {
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync(ResourceNames.IngestApi, cancellationToken)
            .WaitAsync(AppHostFixture.StartupTimeout, cancellationToken);
        return new HttpClient { BaseAddress = fixture.App.GetEndpoint(ResourceNames.IngestApi, "http") };
    }

    private static async Task<Guid> PostAsync(
        HttpClient api, string text, Guid? idempotencyKey, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/feedback")
        {
            Content = JsonContent.Create(new { text, source = "test" }),
        };
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey.ToString());
        }

        using var response = await api.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<SubmitResponse>(cancellationToken);
        return body!.FeedbackId;
    }

    private async Task<FeedbackDbContext> CreateDbContextAsync(CancellationToken cancellationToken)
    {
        await fixture.App.ResourceNotifications.WaitForResourceAsync(
                ResourceNames.Migrations, KnownResourceStates.Finished, cancellationToken)
            .WaitAsync(AppHostFixture.StartupTimeout, cancellationToken);

        var connectionString = await fixture.App.GetConnectionStringAsync(ResourceNames.FeedbackDb, cancellationToken);
        var options = new DbContextOptionsBuilder<FeedbackDbContext>().UseSqlServer(connectionString).Options;
        return new FeedbackDbContext(options);
    }

    private static async Task<Feedback> WaitForFeedbackAsync(
        FeedbackDbContext db, Guid feedbackId, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ProcessingTimeout);

        while (true)
        {
            var stored = await db.Feedback.AsNoTracking().SingleOrDefaultAsync(f => f.Id == feedbackId, timeout.Token);
            if (stored is not null)
            {
                return stored;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500), timeout.Token);
        }
    }

    private sealed record SubmitResponse(Guid FeedbackId);
}
