using FirmaDocs.Application.Jobs;
using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Infrastructure.Persistence.Seeding;
using FirmaDocs.Infrastructure.Queue;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace FirmaDocs.IntegrationTests.Jobs;

// ADR 0004: the dispatcher publishes the outbox in the queue and marks it sent, and two dispatchers never publish the
// same job. ADR 0005: publishing the same job twice leaves a single entry in the stream.
public sealed class OutboxRelayTests(PostgresFixture postgres, RedisFixture redis) : IClassFixture<RedisFixture>, IAsyncLifetime
{
    private string connectionString = string.Empty;
    private ServiceProvider services = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        connectionString = postgres.NewConnectionString("relay");
        DemoKeys.New().MigrateAndSeed(connectionString);
        services = JobServices.Build(connectionString, redis.ConnectionString, configure: s => s.AddScoped<PublishPendingJobs>());
        var queue = services.GetRequiredService<IJobQueue>();
        await queue.EnsureCreatedAsync(Cancellation);
        await queue.ConfigureDeduplicationAsync(Cancellation);
    }

    public async ValueTask DisposeAsync() => await services.DisposeAsync();

    [Fact]
    public async Task Publishes_the_due_jobs_and_marks_them_sent()
    {
        var jobId = await ReceiveDocument();

        var published = await Publish();

        Assert.Equal(1, published);
        Assert.Equal(OutboxStatus.Sent, (await LoadJob(jobId)).Status);
        var entry = Assert.Single(await EntriesOf(jobId));
        Assert.Equal(JobTypes.PrepareDocument, entry["type"]);
        Assert.Equal(DemoData.ClientAId.ToString(), entry["clientId"]);
        Assert.Equal("1", entry["attempt"]);
    }

    [Fact]
    public async Task Publishing_the_same_job_again_leaves_a_single_entry()
    {
        var jobId = await ReceiveDocument();
        await Publish();

        // As if the dispatcher had crashed after publishing and before committing the mark.
        await using (var db = TestDatabase.Open(connectionString, tenant: null))
        {
            await db.Database.ExecuteSqlAsync($"UPDATE outbox_messages SET status = 'Pending', sent_at = NULL WHERE id = {jobId}", Cancellation);
        }

        Assert.Equal(1, await Publish());
        Assert.Single(await EntriesOf(jobId));
        Assert.Equal(OutboxStatus.Sent, (await LoadJob(jobId)).Status);
    }

    [Fact]
    public async Task Two_dispatchers_at_once_publish_each_job_once()
    {
        // ADR 0004: with two dispatchers, each takes different rows (FOR UPDATE SKIP LOCKED). The recording queue
        // keeps repeats, which Redis would hide.
        var jobIds = new[] { await ReceiveDocument(), await ReceiveDocument(), await ReceiveDocument() };
        var queue = new RecordingJobQueue();
        await using var dispatchers = JobServices.Build(connectionString, configure: s => s
            .AddSingleton<IJobQueue>(queue)
            .AddScoped<PublishPendingJobs>());
        var holding = new Checkpoint();
        queue.BeforePublish.Pause = holding.PassAsync;

        // Dispatcher A takes every due job and stops at its first publication, still holding the rows.
        var first = Task.Run(() => Publish(dispatchers), Cancellation);
        await holding.Reached;
        var second = await Publish(dispatchers);
        holding.Release();

        Assert.Equal(0, second);
        Assert.Equal(jobIds.Length, await first);
        Assert.Equal(jobIds.Order(), queue.Published.Select(message => message.JobId).Order());
        foreach (var jobId in jobIds)
        {
            Assert.Equal(OutboxStatus.Sent, (await LoadJob(jobId)).Status);
        }
    }

    // ADR 0021: notices never go through Redis; the notifier reads them from the outbox.
    [Fact]
    public async Task Notices_are_never_published_in_the_queue()
    {
        var jobId = await ReceiveDocument();
        var notice = OutboxMessage.Notice(
            "document.status_changed", DemoData.ClientAId, (await LoadJob(jobId)).RequireDocumentId(), "{}", traceId: null, DateTimeOffset.UtcNow.AddMinutes(-1));
        await using (var db = TestDatabase.Open(connectionString, tenant: null))
        {
            db.OutboxMessages.Add(notice);
            await db.SaveChangesAsync(Cancellation);
        }

        Assert.Equal(1, await Publish());

        Assert.Equal(OutboxStatus.Sent, (await LoadJob(jobId)).Status);
        var stored = await LoadJob(notice.Id);
        Assert.Equal((OutboxStatus.Pending, 0), (stored.Status, stored.Attempt));
        Assert.Empty(await EntriesOf(notice.Id));
    }

    [Fact]
    public async Task The_queue_remembers_published_jobs_for_an_hour()
    {
        var info = await services.GetRequiredService<IConnectionMultiplexer>().GetDatabase().StreamInfoAsync(RedisQueue.Stream);

        Assert.Equal(RedisQueue.IdempotenceSeconds, info.IdmpDuration);
        Assert.Equal(RedisQueue.IdempotenceMaxIds, info.IdmpMaxSize);
    }

    private Task<int> Publish() => Publish(services);

    private static async Task<int> Publish(IServiceProvider dispatcher)
    {
        await using var scope = dispatcher.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PublishPendingJobs>().ExecuteAsync(Cancellation);
    }

    private async Task<Guid> ReceiveDocument()
    {
        var document = Document.Receive(
            Guid.CreateVersion7(),
            new DocumentDetails("Contrato", null, null, null),
            SigningOrder.Parallel,
            expiresAt: null,
            [new NewSigner(Rut.Parse("12.345.678-5"), "Ana Pérez", Email.Parse("ana@example.com"))],
            new DocumentFile(Guid.CreateVersion7(), new string('a', DocumentFile.Sha256Length), 1024),
            new Actor(ActorType.Client, DemoData.ClientAId),
            DateTimeOffset.UtcNow);

        await using var db = TestDatabase.Open(connectionString, DemoData.ClientAId);
        db.Documents.Add(document);
        await db.SaveChangesAsync(Cancellation);
        return (await db.OutboxMessages.SingleAsync(job => job.DocumentId == document.Id && job.Kind == OutboxKind.Job, Cancellation)).Id;
    }

    private async Task<OutboxMessage> LoadJob(Guid jobId)
    {
        await using var db = TestDatabase.Open(connectionString, tenant: null);
        return await db.OutboxMessages.AsNoTracking().SingleAsync(job => job.Id == jobId, Cancellation);
    }

    private async Task<List<Dictionary<string, string>>> EntriesOf(Guid jobId)
    {
        var entries = await services.GetRequiredService<IConnectionMultiplexer>().GetDatabase().StreamRangeAsync(RedisQueue.Stream);
        return
        [
            .. entries
                .Select(entry => entry.Values.ToDictionary(value => value.Name.ToString(), value => value.Value.ToString()))
                .Where(fields => fields["jobId"] == jobId.ToString()),
        ];
    }
}
