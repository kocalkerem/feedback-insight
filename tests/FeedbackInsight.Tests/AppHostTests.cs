namespace FeedbackInsight.Tests;

public class AppHostTests(AppHostFixture fixture) : IClassFixture<AppHostFixture>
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

        using var httpClient = fixture.App.CreateHttpClient(resourceName, "http");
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
