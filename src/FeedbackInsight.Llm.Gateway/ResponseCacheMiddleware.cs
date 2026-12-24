using System.Security.Cryptography;
using System.Text;
using FeedbackInsight.Contracts;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace FeedbackInsight.Llm.Gateway;

// Caches successful POST responses by request content; also records token usage on misses.
public sealed class ResponseCacheMiddleware(
    RequestDelegate next,
    IConnectionMultiplexer redis,
    IOptions<GatewayOptions> options,
    GatewayMetrics metrics,
    ILogger<ResponseCacheMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        if (!HttpMethods.IsPost(request.Method))
        {
            await next(context);
            return;
        }

        var cancellationToken = context.RequestAborted;
        var clientId = request.Headers[LlmGatewayHeaders.ClientId].ToString();

        request.EnableBuffering();
        using var requestBody = new MemoryStream();
        await request.Body.CopyToAsync(requestBody, cancellationToken);
        request.Body.Position = 0;

        var key = CacheKey(request.Method, request.Path + request.QueryString, requestBody.ToArray());
        var database = redis.GetDatabase();

        var cached = await TryRedisAsync(() => database.StringGetAsync(key), RedisValue.Null);
        if (cached.HasValue)
        {
            metrics.RecordCache(clientId, hit: true);
            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "application/json";
            context.Response.Headers[LlmGatewayHeaders.Cache] = "HIT";
            await context.Response.Body.WriteAsync((byte[])cached!, cancellationToken);
            return;
        }

        metrics.RecordCache(clientId, hit: false);

        // Buffer the upstream response so it can be stored and its usage read.
        var originalBody = context.Response.Body;
        using var responseBody = new MemoryStream();
        context.Response.Body = responseBody;
        try
        {
            await next(context);
        }
        finally
        {
            context.Response.Body = originalBody;
        }

        var bytes = responseBody.ToArray();
        if (context.Response.StatusCode == StatusCodes.Status200OK)
        {
            if (LlmUsage.TryRead(bytes) is { } usage)
            {
                metrics.RecordTokens(clientId, usage);
            }

            await TryRedisAsync(() => database.StringSetAsync(key, bytes, options.Value.Cache.TimeToLive), false);
        }

        if (!context.Response.HasStarted)
        {
            context.Response.Headers[LlmGatewayHeaders.Cache] = "MISS";
        }

        await originalBody.WriteAsync(bytes, cancellationToken);
    }

    internal static string CacheKey(string method, string pathAndQuery, ReadOnlySpan<byte> body)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes($"{method.ToUpperInvariant()}\n{pathAndQuery}\n"));
        hash.AppendData(body);
        return $"llmcache:{Convert.ToHexStringLower(hash.GetHashAndReset())}";
    }

    private async Task<T> TryRedisAsync<T>(Func<Task<T>> operation, T fallback)
    {
        try
        {
            return await operation();
        }
        catch (Exception ex) when (ex is RedisException or RedisTimeoutException)
        {
            // Fail open: a cache outage only costs an extra upstream call.
            logger.LogWarning(ex, "Response cache unavailable; continuing without it.");
            return fallback;
        }
    }
}
