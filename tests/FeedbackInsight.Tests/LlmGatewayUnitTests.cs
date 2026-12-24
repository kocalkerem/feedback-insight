using System.Text;
using Azure.Core;
using FeedbackInsight.Llm.Gateway;

namespace FeedbackInsight.Tests;

public class LlmGatewayUnitTests
{
    [Fact]
    public void CacheKey_DependsOnPathAndBody()
    {
        var body = "{\"a\":1}"u8.ToArray();

        var key = ResponseCacheMiddleware.CacheKey("POST", "/openai/v1/chat/completions", body);

        Assert.Equal(key, ResponseCacheMiddleware.CacheKey("post", "/openai/v1/chat/completions", body));
        Assert.NotEqual(key, ResponseCacheMiddleware.CacheKey("POST", "/openai/v1/chat/completions", "{\"a\":2}"u8.ToArray()));
        Assert.NotEqual(key, ResponseCacheMiddleware.CacheKey("POST", "/openai/v1/embeddings", body));
    }

    [Fact]
    public void Usage_IsReadFromCompletion()
    {
        var body = Encoding.UTF8.GetBytes("""{"model":"gpt-5.4-nano","usage":{"prompt_tokens":12,"completion_tokens":5,"total_tokens":17}}""");

        Assert.Equal(new LlmUsage("gpt-5.4-nano", 12, 5), LlmUsage.TryRead(body));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"model":"m"}""")]
    [InlineData("""{"usage":{"prompt_tokens":"x","completion_tokens":1}}""")]
    public void Usage_IsNullWhenMissingOrMalformed(string body)
    {
        Assert.Null(LlmUsage.TryRead(Encoding.UTF8.GetBytes(body)));
    }

    [Theory]
    [InlineData(0, 60)]
    [InlineData(59, 1)]
    [InlineData(60, 60)]
    public void FixedWindow_RetryAfterCountsToWindowEnd(int secondOfMinute, int expectedRetryAfter)
    {
        var now = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero).AddSeconds(secondOfMinute);

        var (_, retryAfter) = RateLimitMiddleware.FixedWindow(now);

        Assert.Equal(expectedRetryAfter, retryAfter);
    }

    [Fact]
    public async Task UpstreamToken_IsCachedUntilNearExpiry()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero));
        var credential = new CountingCredential(time, lifetime: TimeSpan.FromMinutes(60));
        var provider = new UpstreamTokenProvider(credential, time);

        var first = await provider.GetTokenAsync(cancellationToken);
        time.Advance(TimeSpan.FromMinutes(50));
        var cached = await provider.GetTokenAsync(cancellationToken);
        time.Advance(TimeSpan.FromMinutes(6));
        var refreshed = await provider.GetTokenAsync(cancellationToken);

        Assert.Equal(first, cached);
        Assert.NotEqual(first, refreshed);
        Assert.Equal(2, credential.Calls);
    }

    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class CountingCredential(TimeProvider time, TimeSpan lifetime) : TokenCredential
    {
        public int Calls { get; private set; }

        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new($"token-{++Calls}", time.GetUtcNow() + lifetime);

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }
}
