using Microsoft.Extensions.Logging;

namespace FeedbackInsight.Tests;

// Starts the AppHost once and shares it across the test class.
public sealed class AppHostFixture : IAsyncLifetime
{
    public static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(5);

    private DistributedApplication? _app;

    public DistributedApplication App =>
        _app ?? throw new InvalidOperationException("AppHost has not been started.");

    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        // Fresh SQL data on every run: no volume, so tests never see rows from earlier runs.
        var appHost = await DistributedApplicationTestingBuilder.CreateAsync(
            typeof(ResourceNames), [$"--{ResourceNames.EphemeralDataSetting}=true"], cancellationToken);
        appHost.Services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Warning));

        _app = await appHost.BuildAsync(cancellationToken).WaitAsync(StartupTimeout, cancellationToken);
        await _app.StartAsync(cancellationToken).WaitAsync(StartupTimeout, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }
}

// One AppHost (and one set of containers) for every test class that joins this collection.
[CollectionDefinition(Name)]
public sealed class AppHostCollection : ICollectionFixture<AppHostFixture>
{
    public const string Name = "AppHost";
}
