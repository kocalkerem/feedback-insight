using FeedbackInsight.Contracts;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace FeedbackInsight.Llm.Gateway;

// Fixed one-minute window per client, counted in Redis so every gateway replica shares it.
public sealed class RateLimitMiddleware(
    RequestDelegate next,
    IConnectionMultiplexer redis,
    IOptions<GatewayOptions> options,
    GatewayMetrics metrics,
    TimeProvider timeProvider,
    ILogger<RateLimitMiddleware> logger)
{
    internal const int WindowSeconds = 60;

    public async Task InvokeAsync(HttpContext context)
    {
        var clientId = context.Request.Headers[LlmGatewayHeaders.ClientId].ToString();
        if (string.IsNullOrWhiteSpace(clientId))
        {
            await Results.Problem($"The {LlmGatewayHeaders.ClientId} header is required.", statusCode: StatusCodes.Status400BadRequest)
                .ExecuteAsync(context);
            return;
        }

        var (window, retryAfterSeconds) = FixedWindow(timeProvider.GetUtcNow());
        long count;
        try
        {
            var database = redis.GetDatabase();
            var key = $"ratelimit:{clientId}:{window}";
            count = await database.StringIncrementAsync(key);
            if (count == 1)
            {
                // Twice the window: a key the expiry missed belongs to a past window and blocks nothing.
                await database.KeyExpireAsync(key, TimeSpan.FromSeconds(WindowSeconds * 2));
            }
        }
        catch (Exception ex) when (ex is RedisException or RedisTimeoutException)
        {
            // Fail open; RedisTimeoutException is a TimeoutException, not a RedisException.
            logger.LogWarning(ex, "Rate limit store unavailable; letting the request from {ClientId} through.", clientId);
            await next(context);
            return;
        }

        if (count > options.Value.RateLimit.PermitsPerMinute)
        {
            metrics.RecordRateLimited(clientId);
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            context.Response.Headers.RetryAfter = retryAfterSeconds.ToString();
            return;
        }

        await next(context);
    }

    internal static (long Window, long RetryAfterSeconds) FixedWindow(DateTimeOffset now)
    {
        var seconds = now.ToUnixTimeSeconds();
        return (seconds / WindowSeconds, WindowSeconds - seconds % WindowSeconds);
    }
}
