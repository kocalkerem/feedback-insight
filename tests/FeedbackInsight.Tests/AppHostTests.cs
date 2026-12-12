using Microsoft.Extensions.Logging;

namespace FeedbackInsight.Tests;

public class AppHostTests
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(2);

    [Theory]
    [InlineData(ResourceNames.IngestApi)]
    [InlineData(ResourceNames.LlmGateway)]
    [InlineData(ResourceNames.InsightsWeb)]
    public async Task HttpService_BecomesHealthy_AndServesHealthEndpoint(string resourceName)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = await StartAppAsync(cancellationToken);

        await app.ResourceNotifications.WaitForResourceHealthyAsync(resourceName, cancellationToken)
            .WaitAsync(StartupTimeout, cancellationToken);

        using var httpClient = app.CreateHttpClient(resourceName, "http");
        using var response = await httpClient.GetAsync("/health", cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ClassifierWorker_ReachesRunningState()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = await StartAppAsync(cancellationToken);

        await app.ResourceNotifications.WaitForResourceAsync(
                ResourceNames.ClassifierWorker, KnownResourceStates.Running, cancellationToken)
            .WaitAsync(StartupTimeout, cancellationToken);
    }

    private static async Task<DistributedApplication> StartAppAsync(CancellationToken cancellationToken)
    {
        var appHost = await DistributedApplicationTestingBuilder
            .CreateAsync(typeof(ResourceNames), cancellationToken);
        appHost.Services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Warning));

        var app = await appHost.BuildAsync(cancellationToken).WaitAsync(StartupTimeout, cancellationToken);
        await app.StartAsync(cancellationToken).WaitAsync(StartupTimeout, cancellationToken);
        return app;
    }
}
