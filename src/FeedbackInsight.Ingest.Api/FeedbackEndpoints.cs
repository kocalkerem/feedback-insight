using Azure.Messaging.ServiceBus;
using FeedbackInsight.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace FeedbackInsight.Ingest.Api;

public static class FeedbackEndpoints
{
    public const string IdempotencyKeyHeader = "Idempotency-Key";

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

        await sender.SendMessageAsync(
            new ServiceBusMessage(BinaryData.FromObjectAsJson(message))
            {
                MessageId = feedbackId.ToString(),
                ContentType = "application/json",
                Subject = nameof(FeedbackReceived),
            },
            cancellationToken);

        // 202: accepted for processing; the record appears once the worker has handled it.
        return Results.Accepted(value: new SubmitFeedbackResponse(feedbackId));
    }
}

public sealed record SubmitFeedbackRequest(string? Text, string? Source, string? CustomerRef);

public sealed record SubmitFeedbackResponse(Guid FeedbackId);
