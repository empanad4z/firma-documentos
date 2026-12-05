using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Infrastructure.Health;
using FirmaDocs.Infrastructure.Pdf;
using FirmaDocs.Infrastructure.Persistence.Seeding;
using FirmaDocs.Infrastructure.Queue;
using FirmaDocs.Infrastructure.Storage;
using FirmaDocs.Infrastructure.Tenancy;
using FirmaDocs.IntegrationTests.Documents;
using FirmaDocs.Worker;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace FirmaDocs.IntegrationTests.Jobs;

// ADR 0005: a worker that starts claims the messages a stopped worker left idle for more than 60 s, processes them and
// acknowledges them (XACKDEL); with more than three deliveries it gives up the job and the document fails with a
// processing error, which support can retry. Runs the worker's real consumer.
public sealed class SigningJobConsumerTests(PostgresFixture postgres, RedisFixture redis) : IClassFixture<RedisFixture>, IAsyncLifetime
{
    private const string StoppedWorker = "stopped-worker";

    private readonly string storageRoot = Directory.CreateTempSubdirectory("firmadocs-consumer-").FullName;
    private string connectionString = string.Empty;
    private ServiceProvider services = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private IDatabase Redis => services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();

    public async ValueTask InitializeAsync()
    {
        connectionString = postgres.NewConnectionString("consumer");
        DemoKeys.New().MigrateAndSeed(connectionString);
        services = JobServices.Build(connectionString, redis.ConnectionString, storageRoot, s =>
        {
            // What the worker's Program registers, plus the dispatcher's relay to publish the job.
            s.AddJobTenant()
                .AddLocalFileStorage()
                .AddPdfInspector()
                .AddScoped<PrepareDocument>()
                .AddScoped<ProcessJob>()
                .AddScoped<PublishPendingJobs>();
            s.AddHealthChecks().AddDatabaseCheck();
        });

        await Redis.KeyDeleteAsync(RedisQueue.Stream);
        await services.GetRequiredService<IJobQueue>().EnsureCreatedAsync(Cancellation);
    }

    public async ValueTask DisposeAsync()
    {
        await services.DisposeAsync();
        Directory.Delete(storageRoot, recursive: true);
    }

    [Fact]
    public async Task A_message_left_by_a_stopped_worker_is_claimed_on_start_and_processed()
    {
        var documentId = await LeaveWithStoppedWorker(deliveries: 1);

        await RunConsumerUntilTheStreamIsEmpty();

        Assert.Equal(DocumentStatus.InProgress, (await LoadDocument(documentId)).Status);
        Assert.Equal(OutboxStatus.Completed, (await JobServices.JobOfAsync(connectionString, documentId)).Status);
    }

    [Fact]
    public async Task With_more_than_three_deliveries_the_job_is_given_up_and_the_document_fails()
    {
        // Delivered three times already: the claim is the fourth delivery.
        var documentId = await LeaveWithStoppedWorker(deliveries: SigningJobConsumer.MaxDeliveries);

        await RunConsumerUntilTheStreamIsEmpty();

        var document = await LoadDocument(documentId);
        Assert.Equal(DocumentStatus.Failed, document.Status);
        Assert.Equal(FailureReason.ProcessingError, document.FailureReason);
        Assert.Equal(OutboxStatus.Completed, (await JobServices.JobOfAsync(connectionString, documentId)).Status);
    }

    /// <summary>
    /// A received document whose job the dispatcher published and a worker read, delivered <paramref name="deliveries"/>
    /// times, and left without acknowledging two minutes ago.
    /// </summary>
    private async Task<Guid> LeaveWithStoppedWorker(int deliveries)
    {
        var documentId = await services.ReceiveDocumentAsync(connectionString, TestPdfs.Valid);
        await using (var scope = services.CreateAsyncScope())
        {
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<PublishPendingJobs>().ExecuteAsync(Cancellation));
        }

        var read = Assert.Single(await services.GetRequiredService<IJobQueue>().ReadAsync(StoppedWorker, 10, Cancellation));
        await Redis.ExecuteAsync(
            "XCLAIM", RedisQueue.Stream, RedisQueue.Group, StoppedWorker, 0, read.EntryId, "IDLE", 120_000, "RETRYCOUNT", deliveries, "JUSTID");
        return documentId;
    }

    private async Task RunConsumerUntilTheStreamIsEmpty()
    {
        using var consumer = ActivatorUtilities.CreateInstance<SigningJobConsumer>(services);
        await consumer.StartAsync(Cancellation);
        try
        {
            // Acknowledging deletes the message, and it happens after the result is saved.
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (await Redis.StreamLengthAsync(RedisQueue.Stream) > 0)
            {
                Assert.True(DateTime.UtcNow < deadline, "The worker did not process the message left by the stopped one.");
                await Task.Delay(100, Cancellation);
            }
        }
        finally
        {
            await consumer.StopAsync(Cancellation);
        }
    }

    private async Task<Document> LoadDocument(Guid documentId)
    {
        await using var db = TestDatabase.Open(connectionString, DemoData.ClientAId);
        return await db.Documents.AsNoTracking().SingleAsync(document => document.Id == documentId, Cancellation);
    }
}
