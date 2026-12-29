using System.Diagnostics;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using Azure.Messaging.ServiceBus;
using FeedbackInsight.Contracts;
using FeedbackInsight.Ingest.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace FeedbackInsight.Tests;

// What the caller of the API sees when the feedback cannot be put on the queue.
public class SubmitFeedbackQueueOutageTests
{
    private const string InternalDetail = "sb-internal-host.example";

    public static TheoryData<string> SendFailures => new("unreachable", "no permission");

    [Theory]
    [MemberData(nameof(SendFailures))]
    public async Task SendFails_CallerIsToldToTryAgainWithTheSameKey(string failure)
    {
        var sender = new FakeSender((_, _) => throw (failure == "unreachable"
            ? new ServiceBusException(InternalDetail, ServiceBusFailureReason.ServiceCommunicationProblem)
            : new UnauthorizedAccessException(InternalDetail)));
        await using var api = await StartApiAsync(sender);
        using var client = CreateClient(api);
        var key = Guid.NewGuid();

        using var response = await PostAsync(client, key);

        await AssertTryAgainAsync(response, key);
        // The reason belongs in the log, not in the caller's hands.
        Assert.DoesNotContain(InternalDetail, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RepeatWithTheIdFromTheFailure_SendsTheSameMessageIdAgain()
    {
        var tries = 0;
        var sender = new FakeSender((_, _) => ++tries == 1
            ? throw new ServiceBusException("down", ServiceBusFailureReason.ServiceTimeout)
            : Task.CompletedTask);
        await using var api = await StartApiAsync(sender);
        using var client = CreateClient(api);
        using var failed = await PostAsync(client, idempotencyKey: null);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);

        using var repeated = await PostAsync(client, await ReadFeedbackIdAsync(failed));

        Assert.Equal(HttpStatusCode.Accepted, repeated.StatusCode);
        // The worker drops the second one by this id.
        Assert.Equal(2, sender.Messages.Count);
        Assert.Equal(sender.Messages[0].MessageId, sender.Messages[1].MessageId);
        Assert.Equal(sender.Messages[0].Body.ToObjectFromJson<FeedbackReceived>()!.FeedbackId,
            sender.Messages[1].Body.ToObjectFromJson<FeedbackReceived>()!.FeedbackId);
    }

    [Fact]
    public async Task SendFailsWithoutKey_ResponseCarriesTheIdOfTheFailedMessage()
    {
        var sender = new FakeSender((_, _) => throw new ServiceBusException("down", ServiceBusFailureReason.ServiceTimeout));
        await using var api = await StartApiAsync(sender);
        using var client = CreateClient(api);

        using var response = await PostAsync(client, idempotencyKey: null);

        // The message may have reached the queue just before the failure, so a repeat must use its id.
        await AssertTryAgainAsync(response, Guid.Parse(Assert.Single(sender.Messages).MessageId));
    }

    [Fact]
    public async Task ServiceBusAcceptsConnectionsButNeverAnswers_CallerWaitsAtMostTenSeconds()
    {
        using var serviceBus = new SilentServer();
        await using var api = await StartApiAsync(sender: null, serviceBus.Port);
        using var client = CreateClient(api);
        var key = Guid.NewGuid();
        var clock = Stopwatch.StartNew();

        using var response = await PostAsync(client, key);

        Assert.InRange(clock.Elapsed.TotalSeconds, 5, 15);
        await AssertTryAgainAsync(response, key);
        Assert.True(serviceBus.Connections >= 1, "The API never reached the silent Service Bus.");
    }

    [Fact]
    public async Task SendIgnoresItsToken_CallerStillWaitsAtMostTenSeconds()
    {
        var never = new TaskCompletionSource();
        await using var api = await StartApiAsync(new FakeSender((_, _) => never.Task));
        using var client = CreateClient(api);
        var key = Guid.NewGuid();
        var clock = Stopwatch.StartNew();

        using var response = await PostAsync(client, key);

        Assert.InRange(clock.Elapsed.TotalSeconds, 9, 13);
        await AssertTryAgainAsync(response, key);
    }

    [Fact]
    public async Task CallerDisconnects_SendIsCancelledAndNotReportedAsAnOutage()
    {
        var sending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sender = new FakeSender(async (_, token) =>
        {
            sending.SetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, token);
            }
            finally
            {
                cancelled.SetResult();
            }
        });
        var logs = new ErrorLog();
        await using (var api = await StartApiAsync(sender, logs: logs))
        {
            using var client = CreateClient(api);
            using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            var post = PostAsync(client, Guid.NewGuid(), caller.Token);
            await sending.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            await caller.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => post);
            // Well before the ten-second limit, so it is the disconnect that stopped the send.
            await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }

        Assert.Empty(logs.Errors);
    }

    [Fact]
    public async Task SendSucceeds_CallerGetsAcceptedWithTheId()
    {
        var sender = new FakeSender((_, _) => Task.CompletedTask);
        await using var api = await StartApiAsync(sender);
        using var client = CreateClient(api);
        var key = Guid.NewGuid();

        using var response = await PostAsync(client, key);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Null(response.Headers.RetryAfter);
        Assert.Equal(key, await ReadFeedbackIdAsync(response));
        Assert.Equal(key.ToString(), Assert.Single(sender.Messages).MessageId);
    }

    private static async Task AssertTryAgainAsync(HttpResponseMessage response, Guid expectedId)
    {
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(30), response.Headers.RetryAfter?.Delta);
        Assert.Equal(expectedId, await ReadFeedbackIdAsync(response));
    }

    private static async Task<Guid> ReadFeedbackIdAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return body.GetProperty("feedbackId").GetGuid();
    }

    private static Task<HttpResponseMessage> PostAsync(
        HttpClient client, Guid? idempotencyKey, CancellationToken? cancellationToken = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/feedback")
        {
            Content = JsonContent.Create(new { text = "My parcel is late", source = "test" }),
        };
        if (idempotencyKey is not null)
        {
            request.Headers.Add(FeedbackEndpoints.IdempotencyKeyHeader, idempotencyKey.ToString());
        }

        return client.SendAsync(request, cancellationToken ?? TestContext.Current.CancellationToken);
    }

    private static HttpClient CreateClient(WebApplication api) =>
        new() { BaseAddress = new Uri(api.Urls.Single()), Timeout = TimeSpan.FromSeconds(20) };

    // The real endpoint and queue setup on a free port; only the sender can be swapped.
    private static async Task<WebApplication> StartApiAsync(
        ServiceBusSender? sender, int serviceBusPort = 1, ErrorLog? logs = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        if (logs is not null)
        {
            builder.Logging.AddProvider(logs);
        }

        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:messaging"] =
                $"Endpoint=sb://127.0.0.1:{serviceBusPort};SharedAccessKeyName=test;SharedAccessKey=test;UseDevelopmentEmulator=true",
        });
        builder.AddFeedbackQueue();
        builder.Services.AddSingleton(TimeProvider.System);
        if (sender is not null)
        {
            builder.Services.AddSingleton(sender);
        }

        var api = builder.Build();
        api.MapFeedbackEndpoints();
        await api.StartAsync(TestContext.Current.CancellationToken);
        return api;
    }

    private sealed class FakeSender(Func<ServiceBusMessage, CancellationToken, Task> send) : ServiceBusSender
    {
        public List<ServiceBusMessage> Messages { get; } = [];

        public override Task SendMessageAsync(ServiceBusMessage message, CancellationToken cancellationToken = default)
        {
            Messages.Add(message);
            return send(message, cancellationToken);
        }

        public override ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    // Accepts TCP connections and stays silent, like a Service Bus that hangs.
    private sealed class SilentServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly List<TcpClient> _clients = [];
        private int _connections;

        public SilentServer()
        {
            _listener.Start();
            _ = AcceptAsync();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public int Connections => Volatile.Read(ref _connections);

        public void Dispose()
        {
            _listener.Stop();
            _clients.ForEach(client => client.Dispose());
        }

        private async Task AcceptAsync()
        {
            try
            {
                while (true)
                {
                    _clients.Add(await _listener.AcceptTcpClientAsync());
                    Interlocked.Increment(ref _connections);
                }
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or OperationCanceledException)
            {
                // The listener was stopped at the end of the test.
            }
        }
    }

    private sealed class ErrorLog : ILoggerProvider, ILogger
    {
        private readonly List<string> _errors = [];

        public IReadOnlyList<string> Errors
        {
            get { lock (_errors) { return [.. _errors]; } }
        }

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                lock (_errors) { _errors.Add(formatter(state, exception)); }
            }
        }

        public void Dispose()
        {
        }
    }
}
