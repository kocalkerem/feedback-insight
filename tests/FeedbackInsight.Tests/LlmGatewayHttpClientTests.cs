using FeedbackInsight.Classifier.Worker;
using Microsoft.Extensions.Hosting;

namespace FeedbackInsight.Tests;

public class LlmGatewayHttpClientTests
{
    [Fact]
    public async Task SlowAnswer_IsNotCutOffAtTheDefaultTenSeconds()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.AddServiceDefaults();
        builder.AddLlmGatewayHttpClient();
        var model = new SlowModel(TimeSpan.FromSeconds(12));
        builder.Services.AddHttpClient(LlmGatewayHttpClient.Name).ConfigurePrimaryHttpMessageHandler(() => model);
        using var host = builder.Build();
        using var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient(LlmGatewayHttpClient.Name);

        using var response = await client.GetAsync("http://localhost/", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, model.Calls);
    }

    private sealed class SlowModel(TimeSpan delay) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            await Task.Delay(delay, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
