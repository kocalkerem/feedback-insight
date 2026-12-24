using System.Net.Http.Json;
using FeedbackInsight.Contracts;

namespace FeedbackInsight.Tests;

// The gateway in front of the LLM stub: response cache and per-client rate limit.
[Collection(AppHostCollection.Name)]
public class LlmGatewayTests(AppHostFixture fixture)
{
    [Fact]
    public async Task RepeatedRequest_IsServedFromCache()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var gateway = await CreateGatewayClientAsync(cancellationToken);
        var clientId = $"cache-test-{Guid.NewGuid():N}";
        var text = $"Package arrived broken {Guid.NewGuid()}";

        using var first = await SendChatAsync(gateway, clientId, text, cancellationToken);
        using var second = await SendChatAsync(gateway, clientId, text, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal("MISS", CacheHeader(first));
        Assert.Equal("HIT", CacheHeader(second));
        Assert.Equal(
            await first.Content.ReadAsStringAsync(cancellationToken),
            await second.Content.ReadAsStringAsync(cancellationToken));
    }

    [Fact]
    public async Task RequestsOverTheLimit_AreRejectedWith429()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var gateway = await CreateGatewayClientAsync(cancellationToken);
        var clientId = $"limit-test-{Guid.NewGuid():N}";

        // Two windows can split the burst; one of them still gets more than the limit.
        HttpResponseMessage? rejected = null;
        for (var i = 0; i < AppHostFixture.GatewayPermitsPerMinute * 2 + 1 && rejected is null; i++)
        {
            var response = await SendChatAsync(gateway, clientId, $"request {i}", cancellationToken);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                rejected = response;
            }
            else
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                response.Dispose();
            }
        }

        Assert.NotNull(rejected);
        using (rejected)
        {
            var retryAfter = rejected.Headers.RetryAfter?.Delta;
            Assert.NotNull(retryAfter);
            Assert.InRange(retryAfter.Value, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(60));
        }
    }

    private async Task<HttpClient> CreateGatewayClientAsync(CancellationToken cancellationToken)
    {
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync(ResourceNames.LlmGateway, cancellationToken)
            .WaitAsync(AppHostFixture.StartupTimeout, cancellationToken);
        return new HttpClient { BaseAddress = fixture.App.GetEndpoint(ResourceNames.LlmGateway, "http") };
    }

    private static Task<HttpResponseMessage> SendChatAsync(
        HttpClient gateway, string clientId, string text, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/openai/v1/chat/completions")
        {
            Content = JsonContent.Create(new
            {
                model = ResourceNames.StubModel,
                messages = new[] { new { role = "user", content = text } },
            }),
        };
        request.Headers.Add(LlmGatewayHeaders.ClientId, clientId);
        return gateway.SendAsync(request, cancellationToken);
    }

    private static string? CacheHeader(HttpResponseMessage response) =>
        response.Headers.TryGetValues(LlmGatewayHeaders.Cache, out var values) ? values.Single() : null;
}
