using System.Text.Json;
using Cormier.Realtime.Contracts;
using Cormier.Realtime.Redis;
using StackExchange.Redis;

namespace Cormier.Realtime.IntegrationTests;

public sealed class ReplicaTopologyFactAttribute : FactAttribute
{
    public ReplicaTopologyFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("REDIS_TEST_REPLICA_ENDPOINT")))
        {
            Skip = "Requires an isolated primary/replica topology and REDIS_TEST_REPLICA_ENDPOINT.";
        }
    }
}

public sealed class ReplicaPublicationTests
{
    [ReplicaTopologyFact]
    public async Task PublicationFromReplicaSubscriptionReachesPrimaryAndReplicaSubscribers()
    {
        var primary = Environment.GetEnvironmentVariable("REDIS_TEST_ENDPOINT");
        var replica = Environment.GetEnvironmentVariable("REDIS_TEST_REPLICA_ENDPOINT");
        Assert.False(string.IsNullOrWhiteSpace(primary));
        Assert.False(string.IsNullOrWhiteSpace(replica));
        var options = new RedisOptions
        {
            Endpoint = $"{primary},{replica}",
            InstancePrefix = $"integration:replica-publication:{Guid.NewGuid():N}",
        };
        await using var publisherProvider = new RedisConnectionProvider(options);
        await using var receiverProvider = new RedisConnectionProvider(options);
        var publisherConnection = await publisherProvider.GetConnectionAsync(CancellationToken.None);
        var receiverConnection = await receiverProvider.GetConnectionAsync(CancellationToken.None);
        var channel = RedisChannel.Literal($"{options.InstancePrefix}:{options.PubSubChannel}");

        // A subscription can remain on the old primary after it becomes a replica.
        // Reproduce that state without changing a production Redis topology.
        var replicaQueue = await publisherConnection.GetSubscriber().SubscribeAsync(channel, CommandFlags.DemandReplica);
        var primaryQueue = await receiverConnection.GetSubscriber().SubscribeAsync(channel, CommandFlags.DemandMaster);
        try
        {
            var publisherEndpoint = publisherConnection.GetSubscriber().SubscribedEndpoint(channel);
            Assert.NotNull(publisherEndpoint);
            Assert.True(publisherConnection.GetServer(publisherEndpoint).IsReplica);
            var receiverEndpoint = receiverConnection.GetSubscriber().SubscribedEndpoint(channel);
            Assert.NotNull(receiverEndpoint);
            Assert.False(receiverConnection.GetServer(receiverEndpoint).IsReplica);

            var expected = new RealtimeBusMessage(
                Guid.NewGuid().ToString("N"), "tenant-a", null, "orders",
                Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow,
                JsonSerializer.SerializeToElement(new { value = 42 }), "replica-regression");
            var bus = new RedisRealtimeMessageBus(publisherProvider, options);
            await bus.PublishAsync(expected, CancellationToken.None);

            var primaryMessage = await primaryQueue.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            var replicaMessage = await replicaQueue.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(expected.MessageId, JsonDocument.Parse(primaryMessage.Message.ToString()).RootElement.GetProperty("messageId").GetString());
            Assert.Equal(expected.MessageId, JsonDocument.Parse(replicaMessage.Message.ToString()).RootElement.GetProperty("messageId").GetString());
        }
        finally
        {
            await replicaQueue.UnsubscribeAsync();
            await primaryQueue.UnsubscribeAsync();
        }
    }
}
