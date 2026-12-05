using FirmaDocs.Application.Jobs;
using FirmaDocs.Infrastructure.Queue;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace FirmaDocs.IntegrationTests.Jobs;

// ADR 0005: each message goes to a single worker and stays pending, with its delivery count, until acknowledged;
// another worker claims what was left idle, only one of them if two try at once, and acknowledging removes it from
// the stream.
public sealed class RedisStreamsQueueTests(RedisFixture redis) : IClassFixture<RedisFixture>, IAsyncLifetime
{
    private ServiceProvider services = null!;
    private IJobQueue queue = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private IDatabase Redis => services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();

    public async ValueTask InitializeAsync()
    {
        // The queue does not touch PostgreSQL; the connection string is never used.
        services = JobServices.Build("Host=unused", redis.ConnectionString);
        queue = services.GetRequiredService<IJobQueue>();
        await Redis.KeyDeleteAsync(RedisQueue.Stream);
        await queue.EnsureCreatedAsync(Cancellation);
    }

    public async ValueTask DisposeAsync() => await services.DisposeAsync();

    [Fact]
    public async Task A_message_left_idle_is_claimed_with_its_delivery_count_and_acknowledging_removes_it()
    {
        var message = new JobMessage(JobTypes.ApplySignature, JobMessage.CurrentFormatVersion, Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(), "trace-1", Guid.NewGuid());
        await queue.PublishAsync(message, Cancellation);

        var read = Assert.Single(await queue.ReadAsync("worker-a", 10, Cancellation));
        Assert.Equal(message, read.Message);
        Assert.Equal(1, read.Deliveries);
        Assert.Empty(await queue.ReadAsync("worker-b", 10, Cancellation));

        // Worker A stopped without acknowledging it.
        var claimed = Assert.Single(await queue.ClaimIdleAsync("worker-b", TimeSpan.Zero, 10, Cancellation));
        Assert.Equal(read.EntryId, claimed.EntryId);
        Assert.Equal(message, claimed.Message);
        Assert.Equal(2, claimed.Deliveries);

        await queue.AcknowledgeAsync(claimed.EntryId, Cancellation);

        Assert.Empty(await queue.ClaimIdleAsync("worker-c", TimeSpan.Zero, 10, Cancellation));
        Assert.Equal(0, await Redis.StreamLengthAsync(RedisQueue.Stream));
    }

    [Fact]
    public async Task Two_workers_claiming_the_same_idle_message_at_once_get_it_only_once()
    {
        await queue.PublishAsync(NewMessage(), Cancellation);
        var read = Assert.Single(await queue.ReadAsync("worker-a", 10, Cancellation));

        // Worker A stopped two minutes ago: its message is idle longer than the 60 s workers wait before claiming.
        await Redis.ExecuteAsync("XCLAIM", RedisQueue.Stream, RedisQueue.Group, "worker-a", 0, read.EntryId, "IDLE", 120_000, "JUSTID");

        var claims = await Task.WhenAll(
            Task.Run(() => queue.ClaimIdleAsync("worker-b", TimeSpan.FromSeconds(60), 10, Cancellation), Cancellation),
            Task.Run(() => queue.ClaimIdleAsync("worker-c", TimeSpan.FromSeconds(60), 10, Cancellation), Cancellation));

        var claimed = Assert.Single(claims.SelectMany(claim => claim));
        Assert.Equal(read.EntryId, claimed.EntryId);
        Assert.Equal(2, claimed.Deliveries);
    }

    [Fact]
    public async Task Workers_reading_at_once_each_get_different_messages()
    {
        // ADR 0005: with several replicas of the worker, each message goes to a single one.
        const int messages = 30;
        for (var i = 0; i < messages; i++)
        {
            await queue.PublishAsync(NewMessage(), Cancellation);
        }

        string[] consumers = ["worker-a", "worker-b", "worker-c"];
        var reads = await Task.WhenAll(consumers.Select(consumer => Task.Run(() => ReadAll(consumer), Cancellation)));

        var entries = reads.SelectMany(read => read).Select(job => job.EntryId).ToList();
        Assert.Equal(messages, entries.Count);
        Assert.Equal(messages, entries.Distinct().Count());
    }

    [Fact]
    public async Task A_message_in_an_unknown_format_is_delivered_without_content()
    {
        await Redis.StreamAddAsync(RedisQueue.Stream, [new("type", JobTypes.PrepareDocument), new("v", 99), new("jobId", Guid.NewGuid().ToString())]);

        var read = Assert.Single(await queue.ReadAsync("worker-a", 10, Cancellation));

        Assert.Null(read.Message);
    }

    private static JobMessage NewMessage() =>
        new(JobTypes.PrepareDocument, JobMessage.CurrentFormatVersion, Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(), TraceId: null);

    /// <summary>Reads as a worker does, four at a time, until there is nothing new.</summary>
    private async Task<List<QueuedJob>> ReadAll(string consumer)
    {
        var jobs = new List<QueuedJob>();
        IReadOnlyList<QueuedJob> batch;
        while ((batch = await queue.ReadAsync(consumer, 4, Cancellation)).Count > 0)
        {
            jobs.AddRange(batch);
        }

        return jobs;
    }
}
