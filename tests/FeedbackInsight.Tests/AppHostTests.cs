namespace FeedbackInsight.Tests;

[Collection(AppHostCollection.Name)]
public class AppHostTests(AppHostFixture fixture)
{
    [Theory]
    [InlineData(ResourceNames.IngestApi)]
    [InlineData(ResourceNames.LlmGateway)]
    [InlineData(ResourceNames.InsightsWeb)]
    public async Task HttpService_BecomesHealthy_AndServesHealthEndpoint(string resourceName)
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync(resourceName, cancellationToken)
            .WaitAsync(AppHostFixture.StartupTimeout, cancellationToken);

        // No auto-redirect: Aspire's health check must get 200 on http, not a redirect to https.
        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        using var httpClient = new HttpClient(handler) { BaseAddress = fixture.App.GetEndpoint(resourceName, "http") };
        using var response = await httpClient.GetAsync("/health", cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ClassifierWorker_ReachesRunningState()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await fixture.App.ResourceNotifications.WaitForResourceAsync(
                ResourceNames.ClassifierWorker, KnownResourceStates.Running, cancellationToken)
            .WaitAsync(AppHostFixture.StartupTimeout, cancellationToken);
    }
}
