using System.Net.Http.Json;
using FeedbackInsight.Data;
using Microsoft.EntityFrameworkCore;

namespace FeedbackInsight.Tests;

// Steps shared by the end-to-end tests: post feedback, open the database, wait for the stored row.
internal static class PipelineTestExtensions
{
    private static readonly TimeSpan ProcessingTimeout = TimeSpan.FromSeconds(60);

    public static async Task<HttpClient> CreateApiClientAsync(
        this AppHostFixture fixture, CancellationToken cancellationToken)
    {
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync(ResourceNames.IngestApi, cancellationToken)
            .WaitAsync(AppHostFixture.StartupTimeout, cancellationToken);
        return new HttpClient { BaseAddress = fixture.App.GetEndpoint(ResourceNames.IngestApi, "http") };
    }

    public static async Task<Guid> PostFeedbackAsync(
        this HttpClient api, string text, Guid? idempotencyKey, CancellationToken cancellationToken)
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

    public static async Task<FeedbackDbContext> CreateDbContextAsync(
        this AppHostFixture fixture, CancellationToken cancellationToken)
    {
        await fixture.App.ResourceNotifications.WaitForResourceAsync(
                ResourceNames.Migrations, KnownResourceStates.Finished, cancellationToken)
            .WaitAsync(AppHostFixture.StartupTimeout, cancellationToken);

        var connectionString = await fixture.App.GetConnectionStringAsync(ResourceNames.FeedbackDb, cancellationToken);
        var options = new DbContextOptionsBuilder<FeedbackDbContext>().UseSqlServer(connectionString).Options;
        return new FeedbackDbContext(options);
    }

    public static async Task<Feedback> WaitForFeedbackAsync(
        this FeedbackDbContext db, Guid feedbackId, CancellationToken cancellationToken, TimeSpan? processingTimeout = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(processingTimeout ?? ProcessingTimeout);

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
