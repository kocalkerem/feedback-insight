using System.ClientModel;
using System.ClientModel.Primitives;
using Azure.Messaging.ServiceBus;
using FeedbackInsight.Classifier.Worker;
using FeedbackInsight.Contracts;
using FeedbackInsight.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace FeedbackInsight.Tests;

// The worker's pause logic without containers: what counts as an outage, holding the message, probing, resuming.
public class OutageTests
{
    private static readonly FeedbackClassification Answer = new(Sentiment.Neutral, "General", Urgency.Low);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public static TheoryData<Exception> OutageFailures =>
    [
        Http(0), Http(401), Http(403), Http(408), Http(429), Http(500), Http(502), Http(503),
        new HttpRequestException("refused"),
        new TaskCanceledException("client timeout"),
        new TimeoutRejectedException(),
        new BrokenCircuitException(),
        new RetryLimitExceededException("sql retries used up"),
    ];

    // Failures that can belong to one message: a rejected text, an invalid model answer, an unexpected error.
    public static TheoryData<Exception> SuspectFailures =>
        [Http(400), Http(404), new InvalidDataException("bad answer"), new InvalidOperationException("bug")];

    [Theory]
    [MemberData(nameof(OutageFailures), DisableDiscoveryEnumeration = true)]
    public void OutageFailure_StopsAtTheFirstMessage(Exception failure)
    {
        var detector = new OutageDetector();

        Assert.True(detector.ReportFailure(Guid.NewGuid(), failure));
        Assert.True(detector.OutageDetected.IsCompleted);
    }

    [Theory]
    [MemberData(nameof(SuspectFailures), DisableDiscoveryEnumeration = true)]
    public void SuspectFailure_StopsOnlyAfterThreeDifferentMessages(Exception failure)
    {
        var detector = new OutageDetector();
        var badMessage = Guid.NewGuid();

        // One bad message uses all its deliveries without stopping the others.
        for (var delivery = 0; delivery < 5; delivery++)
        {
            Assert.False(detector.ReportFailure(badMessage, failure));
        }

        Assert.False(detector.ReportFailure(Guid.NewGuid(), failure));
        Assert.False(detector.OutageDetected.IsCompleted);
        Assert.True(detector.ReportFailure(Guid.NewGuid(), failure));
        Assert.True(detector.OutageDetected.IsCompleted);
    }

    [Fact]
    public void LostLock_NeverStopsReceiving()
    {
        var detector = new OutageDetector();

        for (var i = 0; i < 5; i++)
        {
            Assert.False(detector.ReportFailure(
                Guid.NewGuid(), new ServiceBusException("lost", ServiceBusFailureReason.MessageLockLost)));
        }
    }

    [Fact]
    public void Success_RestartsTheSuspectCount()
    {
        var detector = new OutageDetector();
        detector.ReportFailure(Guid.NewGuid(), Http(400));
        detector.ReportFailure(Guid.NewGuid(), Http(400));

        detector.ReportSuccess();

        Assert.False(detector.ReportFailure(Guid.NewGuid(), Http(400)));
    }

    [Fact]
    public void Reset_ArmsANewSignal()
    {
        var detector = new OutageDetector();
        detector.ReportFailure(Guid.NewGuid(), Http(503));

        detector.Reset();

        Assert.False(detector.OutageDetected.IsCompleted);
        Assert.True(detector.ReportFailure(Guid.NewGuid(), Http(503)));
        Assert.True(detector.OutageDetected.IsCompleted);
    }

    [Fact]
    public void ResumesWithoutSuccess_GrowUntilAMessageIsHandled()
    {
        var detector = new OutageDetector();
        detector.Reset();
        detector.Reset();
        Assert.Equal(2, detector.ResumesWithoutSuccess);

        detector.ReportSuccess();

        Assert.Equal(0, detector.ResumesWithoutSuccess);
    }

    [Theory]
    [InlineData(0, new[] { 15, 30, 60, 60, 60 })]
    [InlineData(1, new[] { 30, 60, 60, 60, 60 })]
    [InlineData(7, new[] { 60, 60, 60, 60, 60 })]
    public async Task Probe_BacksOffToOneMinute(int firstAttempt, int[] expectedSeconds)
    {
        var time = new InstantTimeProvider();
        var calls = 0;
        var check = new FakeCheck(() => ++calls < 5 ? Task.FromException(Http(503)) : Task.CompletedTask);

        await new RecoveryProbe([check], time, NullLogger<RecoveryProbe>.Instance)
            .WaitUntilAvailableAsync(firstAttempt, TestContext.Current.CancellationToken)
            .WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.Equal(expectedSeconds, time.Delays.Select(d => (int)d.TotalSeconds));
    }

    [Fact]
    public async Task Probe_NeedsEveryDependency()
    {
        var time = new InstantTimeProvider();
        var sqlCalls = 0;
        var sql = new FakeCheck(() => ++sqlCalls < 3 ? Task.FromException(new InvalidOperationException("sql")) : Task.CompletedTask);
        var llm = new FakeCheck(() => Task.CompletedTask);

        await new RecoveryProbe([llm, sql], time, NullLogger<RecoveryProbe>.Instance)
            .WaitUntilAvailableAsync(0, TestContext.Current.CancellationToken)
            .WaitAsync(Timeout, TestContext.Current.CancellationToken);

        Assert.Equal(3, sqlCalls);
    }

    [Fact]
    public async Task LlmCheck_AsksADifferentQuestionEachTime()
    {
        var texts = new List<string>();
        var check = new LlmCheck(new FakeClassifier(text =>
        {
            texts.Add(text);
            return Task.FromResult(Answer);
        }));

        await check.CheckAsync(TestContext.Current.CancellationToken);
        await check.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, texts.Distinct().Count());
    }

    [Fact]
    public async Task UnreachableSql_HoldsTheMessageUntilReceivingStops_ThenReleasesIt()
    {
        var detector = new OutageDetector();
        var receiver = new FakeReceiver();
        await using var services = Services("Server=127.0.0.1,1;Connect Timeout=2;Encrypt=False");
        using var receiving = new CancellationTokenSource();

        var handling = CreateHandler(services, detector).HandleAsync(NewDelivery(receiver, receiving.Token));

        await detector.OutageDetected.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.False(handling.IsCompleted);
        Assert.Empty(receiver.AbandonTokensCancelled);

        await receiving.CancelAsync();
        await handling.WaitAsync(Timeout, TestContext.Current.CancellationToken);
        Assert.Equal([false], receiver.AbandonTokensCancelled);
    }

    [Fact]
    public async Task Worker_StopsReceiving_AndResumesAfterRecovery()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var detector = new OutageDetector();
        var processor = new FakeProcessor();
        var isBack = new TaskCompletionSource();
        using var worker = CreateWorker(processor, detector, new FakeCheck(() => isBack.Task), new InstantTimeProvider());

        await worker.StartAsync(cancellationToken);
        await processor.WaitForAsync("start", cancellationToken);
        detector.ReportFailure(Guid.NewGuid(), Http(503));
        await processor.WaitForAsync("stop", cancellationToken);
        Assert.Equal(0, processor.Pending);

        isBack.SetResult();
        await processor.WaitForAsync("start", cancellationToken);
        Assert.False(detector.OutageDetected.IsCompleted);

        await worker.StopAsync(cancellationToken);
    }

    [Fact]
    public async Task Worker_ShutsDownPromptly_WhilePaused()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var detector = new OutageDetector();
        var processor = new FakeProcessor();
        // Real clock: the worker is inside the first 15 s wait when shutdown comes.
        using var worker = CreateWorker(processor, detector, new FakeCheck(() => Task.CompletedTask), TimeProvider.System);

        await worker.StartAsync(cancellationToken);
        await processor.WaitForAsync("start", cancellationToken);
        detector.ReportFailure(Guid.NewGuid(), Http(503));
        await processor.WaitForAsync("stop", cancellationToken);

        await worker.StopAsync(cancellationToken).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        Assert.True(worker.ExecuteTask!.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task StoppedReceiving_ReleasesTheMessageAtOnce()
    {
        var detector = new OutageDetector();
        var receiver = new FakeReceiver();
        // Never connects: the cancelled token ends the first query.
        await using var services = Services("Server=unused.invalid");
        using var receiving = new CancellationTokenSource();
        await receiving.CancelAsync();

        await CreateHandler(services, detector).HandleAsync(NewDelivery(receiver, receiving.Token));

        // The release itself must not use the cancelled token, and a normal stop is not an outage.
        Assert.Equal([false], receiver.AbandonTokensCancelled);
        Assert.False(detector.OutageDetected.IsCompleted);
    }

    private static ClientResultException Http(int status) => new($"status {status}", new FakeResponse(status));

    private static ServiceProvider Services(string connectionString) => new ServiceCollection()
        .AddDbContext<FeedbackDbContext>(o => o.UseSqlServer(connectionString))
        .BuildServiceProvider();

    private static FeedbackMessageHandler CreateHandler(IServiceProvider services, OutageDetector detector) => new(
        services.GetRequiredService<IServiceScopeFactory>(),
        new FakeClassifier(_ => Task.FromResult(Answer)),
        detector,
        TimeProvider.System,
        NullLogger<FeedbackMessageHandler>.Instance);

    private static ProcessMessageEventArgs NewDelivery(ServiceBusReceiver receiver, CancellationToken receiving) => new(
        ServiceBusModelFactory.ServiceBusReceivedMessage(BinaryData.FromObjectAsJson(
            new FeedbackReceived(Guid.NewGuid(), "text", "test", null, DateTimeOffset.UtcNow))),
        receiver,
        receiving);

    private static Worker CreateWorker(
        FakeProcessor processor, OutageDetector detector, IDependencyCheck check, TimeProvider time)
    {
        // No message is delivered here, so the handler's services are never used.
        var handler = new FeedbackMessageHandler(null!, null!, detector, time, NullLogger<FeedbackMessageHandler>.Instance);
        var probe = new RecoveryProbe([check], time, NullLogger<RecoveryProbe>.Instance);
        return new Worker(new FakeServiceBusClient(processor), handler, detector, probe, NullLogger<Worker>.Instance);
    }

    private sealed class FakeCheck(Func<Task> check) : IDependencyCheck
    {
        public Task CheckAsync(CancellationToken cancellationToken) => check().WaitAsync(cancellationToken);
    }

    private sealed class FakeClassifier(Func<string, Task<FeedbackClassification>> classify) : IFeedbackClassifier
    {
        public string Version => "fake";

        public async Task<FeedbackClassification> ClassifyAsync(string text, CancellationToken cancellationToken) =>
            await classify(text).WaitAsync(cancellationToken);
    }

    // Records each requested delay and fires it at once.
    private sealed class InstantTimeProvider : TimeProvider
    {
        public List<TimeSpan> Delays { get; } = [];

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Delays.Add(dueTime);
            return base.CreateTimer(callback, state, TimeSpan.Zero, period);
        }
    }

    private sealed class FakeReceiver : ServiceBusReceiver
    {
        public List<bool> AbandonTokensCancelled { get; } = [];

        public override Task AbandonMessageAsync(
            ServiceBusReceivedMessage message,
            IDictionary<string, object>? propertiesToModify = null,
            CancellationToken cancellationToken = default)
        {
            AbandonTokensCancelled.Add(cancellationToken.IsCancellationRequested);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeServiceBusClient(ServiceBusProcessor processor) : ServiceBusClient
    {
        public override ServiceBusProcessor CreateProcessor(string queueName, ServiceBusProcessorOptions options) => processor;
    }

    private sealed class FakeProcessor : ServiceBusProcessor
    {
        private readonly System.Threading.Channels.Channel<string> _calls =
            System.Threading.Channels.Channel.CreateUnbounded<string>();

        public int Pending => _calls.Reader.Count;

        public override Task StartProcessingAsync(CancellationToken cancellationToken = default) => Record("start");

        public override Task StopProcessingAsync(CancellationToken cancellationToken = default) => Record("stop");

        public override Task CloseAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public async Task WaitForAsync(string call, CancellationToken cancellationToken) =>
            Assert.Equal(call, await _calls.Reader.ReadAsync(cancellationToken).AsTask().WaitAsync(Timeout, cancellationToken));

        private Task Record(string call)
        {
            _calls.Writer.TryWrite(call);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeResponse(int status) : PipelineResponse
    {
        public override int Status => status;
        public override string ReasonPhrase => string.Empty;
        public override Stream? ContentStream { get; set; }
        public override BinaryData Content => BinaryData.FromString(string.Empty);
        protected override PipelineResponseHeaders HeadersCore => throw new NotSupportedException();
        public override BinaryData BufferContent(CancellationToken cancellationToken = default) => Content;
        public override ValueTask<BinaryData> BufferContentAsync(CancellationToken cancellationToken = default) => new(Content);
        public override void Dispose()
        {
        }
    }
}
