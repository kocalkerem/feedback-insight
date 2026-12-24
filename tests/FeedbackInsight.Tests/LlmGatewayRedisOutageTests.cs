using System.Diagnostics.Metrics;
using System.Reflection;
using System.Text;
using FeedbackInsight.Contracts;
using FeedbackInsight.Llm.Gateway;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace FeedbackInsight.Tests;

// Redis being down or slow must not stop requests from reaching the model.
public class LlmGatewayRedisOutageTests
{
    public static TheoryData<string> Outages => new("down", "slow");

    [Theory]
    [MemberData(nameof(Outages))]
    public async Task RateLimit_LetsRequestThrough(string outage)
    {
        var forwarded = 0;
        var middleware = new RateLimitMiddleware(
            _ => { forwarded++; return Task.CompletedTask; },
            FailingRedis.Create(outage), Options.Create(new GatewayOptions()), CreateMetrics(),
            TimeProvider.System, NullLogger<RateLimitMiddleware>.Instance);
        var context = CreateRequest();

        await middleware.InvokeAsync(context);

        Assert.Equal(1, forwarded);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Outages))]
    public async Task ResponseCache_ReturnsUpstreamResponse(string outage)
    {
        var middleware = new ResponseCacheMiddleware(
            context => context.Response.WriteAsync("upstream reply"),
            FailingRedis.Create(outage), Options.Create(new GatewayOptions()), CreateMetrics(),
            NullLogger<ResponseCacheMiddleware>.Instance);
        var context = CreateRequest();
        using var responseBody = new MemoryStream();
        context.Response.Body = responseBody;

        await middleware.InvokeAsync(context);

        Assert.Equal("upstream reply", Encoding.UTF8.GetString(responseBody.ToArray()));
        Assert.Equal("MISS", context.Response.Headers[LlmGatewayHeaders.Cache].ToString());
    }

    private static DefaultHttpContext CreateRequest()
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.Path = "/openai/v1/chat/completions";
        context.Request.Headers[LlmGatewayHeaders.ClientId] = "outage-test";
        context.Request.Body = new MemoryStream("{}"u8.ToArray());
        return context;
    }

    private static GatewayMetrics CreateMetrics() =>
        new(new ServiceCollection().AddMetrics().BuildServiceProvider().GetRequiredService<IMeterFactory>());

    // Hands out a database whose every command fails the way StackExchange.Redis does.
    public class FailingRedis : DispatchProxy
    {
        private string _outage = "";

        public static IConnectionMultiplexer Create(string outage) => Proxy<IConnectionMultiplexer>(outage);

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IConnectionMultiplexer.GetDatabase))
            {
                return Proxy<IDatabase>(_outage);
            }

            throw _outage == "down"
                ? new RedisConnectionException(ConnectionFailureType.UnableToConnect, "down")
                : new RedisTimeoutException("slow", CommandStatus.Sent);
        }

        private static T Proxy<T>(string outage) where T : class
        {
            var proxy = Create<T, FailingRedis>();
            ((FailingRedis)(object)proxy)._outage = outage;
            return proxy;
        }
    }
}
