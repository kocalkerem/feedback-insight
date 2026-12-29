using Azure.Messaging.ServiceBus;
using FeedbackInsight.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace FeedbackInsight.Ingest.Api;

public static class FeedbackEndpoints
{
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    // Covers the client's own retries, which can otherwise take minutes.
    private static readonly TimeSpan SendLimit = TimeSpan.FromSeconds(10);
    private const int RetryAfterSeconds = 30;

    public static IEndpointRouteBuilder MapFeedbackEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/feedback", SubmitAsync);
        return app;
    }

    private static async Task<IResult> SubmitAsync(
        SubmitFeedbackRequest request,
        [FromHeader(Name = IdempotencyKeyHeader)] string? idempotencyKey,
        ServiceBusSender sender,
        TimeProvider timeProvider,
        ILoggerFactory loggerFactory,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var errors = SubmitFeedbackRequestValidator.Validate(request);

        // A retried request with the same key gets the same id, so the database primary key drops the duplicate.
        var feedbackId = Guid.CreateVersion7();
        if (idempotencyKey is not null && !Guid.TryParse(idempotencyKey, out feedbackId))
        {
            errors[IdempotencyKeyHeader] = ["Must be a GUID."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var message = new FeedbackReceived(
            feedbackId,
            request.Text!.Trim(),
            request.Source!.Trim(),
            string.IsNullOrWhiteSpace(request.CustomerRef) ? null : request.CustomerRef.Trim(),
            timeProvider.GetUtcNow());

        using var sendLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        sendLimit.CancelAfter(SendLimit);
        try
        {
            // WaitAsync: while a connection hangs, the client itself notices the token too late.
            await sender.SendMessageAsync(
                new ServiceBusMessage(BinaryData.FromObjectAsJson(message))
                {
                    MessageId = feedbackId.ToString(),
                    ContentType = "application/json",
                    Subject = nameof(FeedbackReceived),
                },
                sendLimit.Token).WaitAsync(sendLimit.Token);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            loggerFactory.CreateLogger(typeof(FeedbackEndpoints))
                .LogError(ex, "Feedback {FeedbackId} could not be queued.", feedbackId);
            return TryAgainLater(httpContext, feedbackId);
        }

        // 202: accepted for processing; the record appears once the worker has handled it.
        return Results.Accepted(value: new SubmitFeedbackResponse(feedbackId));
    }

    // Carries the id because the message may have been queued just before the failure; a repeat with it stays one record.
    private static IResult TryAgainLater(HttpContext httpContext, Guid feedbackId)
    {
        httpContext.Response.Headers.RetryAfter = RetryAfterSeconds.ToString();
        return Results.Problem(
            $"The feedback was not saved. Send it again with this feedbackId in the {IdempotencyKeyHeader} header.",
            statusCode: StatusCodes.Status503ServiceUnavailable,
            extensions: new Dictionary<string, object?> { ["feedbackId"] = feedbackId });
    }
}

public sealed record SubmitFeedbackRequest(string? Text, string? Source, string? CustomerRef);

public sealed record SubmitFeedbackResponse(Guid FeedbackId);
