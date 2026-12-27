using Azure.Messaging.ServiceBus;
using FeedbackInsight.Contracts;
using Microsoft.Data.SqlClient;

namespace FeedbackInsight.Tests;

// The LLM or the database is down for a while: messages must wait in the queue and be stored after recovery.
[Collection(AppHostCollection.Name)]
public class OutagePipelineTests(AppHostFixture fixture)
{
    private static readonly TimeSpan RecoveryTimeout = TimeSpan.FromMinutes(3);

    [Fact]
    public async Task LlmOutage_KeepsMessagesInTheQueue_AndTheyAreStoredAfterRecovery()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var api = await fixture.CreateApiClientAsync(cancellationToken);
        await using var db = await fixture.CreateDbContextAsync(cancellationToken);
        await using var serviceBus = new ServiceBusClient(
            await fixture.App.GetConnectionStringAsync(ResourceNames.Messaging, cancellationToken));
        await using var queue = serviceBus.CreateReceiver(QueueNames.FeedbackReceived);
        await using var deadLetters = serviceBus.CreateReceiver(
            QueueNames.FeedbackReceived, new ServiceBusReceiverOptions { SubQueue = SubQueue.DeadLetter });

        Guid hitByOutage;
        Guid sentDuringPause;
        await SetOutageAsync(true, cancellationToken);
        try
        {
            hitByOutage = await api.PostFeedbackAsync($"Outage {Guid.NewGuid()}", idempotencyKey: null, cancellationToken);

            // The worker's HTTP retries take about 15 s; then it stops receiving and releases the message.
            await WaitForDeliveriesAsync(queue, hitByOutage, cancellationToken);
            sentDuringPause = await api.PostFeedbackAsync($"Outage {Guid.NewGuid()}", idempotencyKey: null, cancellationToken);

            // Long enough for a worker that keeps receiving to use another delivery of each.
            await Task.Delay(TimeSpan.FromSeconds(25), cancellationToken);

            Assert.Equal(1, await DeliveryCountAsync(queue, hitByOutage, cancellationToken));
            Assert.Equal(0, await DeliveryCountAsync(queue, sentDuringPause, cancellationToken));
        }
        finally
        {
            await SetOutageAsync(false, CancellationToken.None);
        }

        await db.WaitForFeedbackAsync(hitByOutage, cancellationToken, RecoveryTimeout);
        await db.WaitForFeedbackAsync(sentDuringPause, cancellationToken, RecoveryTimeout);
        Assert.Null(await DeliveryCountAsync(deadLetters, hitByOutage, cancellationToken));
        Assert.Null(await DeliveryCountAsync(deadLetters, sentDuringPause, cancellationToken));
    }

    [Fact]
    public async Task SqlOutage_KeepsMessagesInTheQueue_AndTheyAreStoredAfterRecovery()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var api = await fixture.CreateApiClientAsync(cancellationToken);
        await using var db = await fixture.CreateDbContextAsync(cancellationToken);
        await using var serviceBus = new ServiceBusClient(
            await fixture.App.GetConnectionStringAsync(ResourceNames.Messaging, cancellationToken));
        await using var queue = serviceBus.CreateReceiver(QueueNames.FeedbackReceived);

        Guid hitByOutage;
        Guid sentDuringPause;
        await SetDatabaseStateAsync("OFFLINE WITH ROLLBACK IMMEDIATE", cancellationToken);
        try
        {
            hitByOutage = await api.PostFeedbackAsync($"Outage {Guid.NewGuid()}", idempotencyKey: null, cancellationToken);

            // EF retries for about a minute; then the worker stops receiving and releases the message.
            await WaitForDeliveriesAsync(queue, hitByOutage, cancellationToken);
            sentDuringPause = await api.PostFeedbackAsync($"Outage {Guid.NewGuid()}", idempotencyKey: null, cancellationToken);
            await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);

            // A worker that keeps receiving would hold both messages locked, out of reach for this receiver.
            var waiting = new Dictionary<Guid, ServiceBusReceivedMessage>();
            while (await queue.ReceiveMessageAsync(TimeSpan.FromSeconds(3), cancellationToken) is { } message)
            {
                waiting.Add(message.Body.ToObjectFromJson<FeedbackReceived>()!.FeedbackId, message);
            }

            foreach (var message in waiting.Values)
            {
                await queue.AbandonMessageAsync(message, cancellationToken: cancellationToken);
            }

            // Both counts include this test's own delivery.
            Assert.Equal(2, waiting.GetValueOrDefault(hitByOutage)?.DeliveryCount);
            Assert.Equal(1, waiting.GetValueOrDefault(sentDuringPause)?.DeliveryCount);
        }
        finally
        {
            await SetDatabaseStateAsync("ONLINE", CancellationToken.None);
        }

        await db.WaitForFeedbackAsync(hitByOutage, cancellationToken, RecoveryTimeout);
        await db.WaitForFeedbackAsync(sentDuringPause, cancellationToken, RecoveryTimeout);
    }

    private async Task SetDatabaseStateAsync(string state, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(
            await fixture.App.GetConnectionStringAsync(ResourceNames.Sql, cancellationToken));
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"ALTER DATABASE [{ResourceNames.FeedbackDb}] SET {state}";
        await command.ExecuteNonQueryAsync(cancellationToken);
        // Pooled connections to the closed database are broken.
        SqlConnection.ClearAllPools();
    }

    private async Task SetOutageAsync(bool enabled, CancellationToken cancellationToken)
    {
        using var stub = new HttpClient { BaseAddress = fixture.App.GetEndpoint(ResourceNames.LlmStub, "http") };
        using var response = await stub.PutAsync($"/outage/{enabled}", content: null, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private static async Task WaitForDeliveriesAsync(
        ServiceBusReceiver receiver, Guid feedbackId, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        while (await DeliveryCountAsync(receiver, feedbackId, timeout.Token) is not > 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500), timeout.Token);
        }
    }

    // Peeking takes no lock and uses no delivery. Null: the message is not in this queue.
    private static async Task<int?> DeliveryCountAsync(
        ServiceBusReceiver receiver, Guid feedbackId, CancellationToken cancellationToken)
    {
        var messages = await receiver.PeekMessagesAsync(100, fromSequenceNumber: 0, cancellationToken);
        return messages
            .FirstOrDefault(m => m.Body.ToString().Contains(feedbackId.ToString(), StringComparison.OrdinalIgnoreCase))
            ?.DeliveryCount;
    }
}
