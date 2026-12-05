using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Application.Persistence;
using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Infrastructure.Pdf;
using FirmaDocs.Infrastructure.Persistence.Seeding;
using FirmaDocs.Infrastructure.Storage;
using FirmaDocs.Infrastructure.Tenancy;
using FirmaDocs.IntegrationTests.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FirmaDocs.IntegrationTests.Jobs;

// ADR 0005: the worker processes a message while its job is not completed and has the same attempt, and saves the
// result together with the job's completion. ADR 0014: an unreadable PDF fails the document.
public sealed class ProcessJobTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly string storageRoot = Directory.CreateTempSubdirectory("firmadocs-jobs-").FullName;
    private string connectionString = string.Empty;
    private ServiceProvider services = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        connectionString = postgres.NewConnectionString("jobs");
        DemoKeys.New().MigrateAndSeed(connectionString);
        services = JobServices.Build(connectionString, storageRoot: storageRoot, configure: s => s
            .AddJobTenant()
            .AddLocalFileStorage()
            .AddPdfInspector()
            .AddScoped<PrepareDocument>()
            .AddScoped<ProcessJob>());
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await services.DisposeAsync();
        Directory.Delete(storageRoot, recursive: true);
    }

    [Fact]
    public async Task A_message_read_before_the_dispatcher_commits_is_processed_and_the_job_ends_completed()
    {
        var documentId = await ReceiveDocument(TestPdfs.Valid);

        // The dispatcher locks the job and publishes it, but has not committed the SENT mark yet.
        await using var dispatcher = services.CreateAsyncScope();
        var unitOfWork = dispatcher.ServiceProvider.GetRequiredService<IUnitOfWork>();
        await using var transaction = await unitOfWork.BeginTransactionAsync(Cancellation);
        var job = Assert.Single(await dispatcher.ServiceProvider.GetRequiredService<IOutbox>().LockDueAsync(DateTimeOffset.UtcNow, 10, Cancellation));
        var message = JobMessage.From(job);

        // The worker still sees PENDING, prepares the document and waits for the dispatcher's lock to save it.
        var processing = Task.Run(() => Process(message), Cancellation);
        await WaitUntilWaitingForALock(processing);

        job.MarkSent(DateTimeOffset.UtcNow);
        await unitOfWork.SaveChangesAsync(Cancellation);
        await transaction.CommitAsync(Cancellation);

        Assert.Equal(JobOutcome.Completed, await processing);
        Assert.Equal(OutboxStatus.Completed, (await LoadJob(job.Id)).Status);
        Assert.Equal(DocumentStatus.InProgress, (await LoadDocument(documentId)).Status);
    }

    [Fact]
    public async Task A_repeated_message_or_one_of_another_attempt_is_skipped()
    {
        var documentId = await ReceiveDocument(TestPdfs.Valid);
        var message = JobMessage.From(await PendingJobOf(documentId));

        Assert.Equal(JobOutcome.Skipped, await Process(message with { Attempt = message.Attempt + 1 }));
        Assert.Equal(JobOutcome.Completed, await Process(message));
        Assert.Equal(JobOutcome.Skipped, await Process(message));
        Assert.Equal(DocumentStatus.InProgress, (await LoadDocument(documentId)).Status);
    }

    [Fact]
    public async Task An_unreadable_PDF_fails_the_document_and_completes_the_job()
    {
        var documentId = await ReceiveDocument(TestPdfs.Truncated);
        var job = await PendingJobOf(documentId);

        Assert.Equal(JobOutcome.Completed, await Process(JobMessage.From(job)));

        var document = await LoadDocument(documentId);
        Assert.Equal(DocumentStatus.Failed, document.Status);
        Assert.Equal(FailureReason.PdfUnreadable, document.FailureReason);
        Assert.Equal(OutboxStatus.Completed, (await LoadJob(job.Id)).Status);
    }

    [Fact]
    public async Task Giving_up_fails_the_document_with_a_processing_error()
    {
        var documentId = await ReceiveDocument(TestPdfs.Valid);
        var job = await PendingJobOf(documentId);

        Assert.Equal(JobOutcome.GivenUp, await Process(JobMessage.From(job), giveUp: true));

        var document = await LoadDocument(documentId);
        Assert.Equal(DocumentStatus.Failed, document.Status);
        Assert.Equal(FailureReason.ProcessingError, document.FailureReason);
    }

    private async Task<JobOutcome> Process(JobMessage message, bool giveUp = false)
    {
        // As the worker does: a scope per message, with its client as the current one.
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.SetJobClient(message.ClientId);
        var processJob = scope.ServiceProvider.GetRequiredService<ProcessJob>();
        return giveUp ? await processJob.GiveUpAsync(message, Cancellation) : await processJob.ExecuteAsync(message, Cancellation);
    }

    private async Task WaitUntilWaitingForALock(Task processing)
    {
        await using var db = TestDatabase.Open(connectionString, tenant: null);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (await TestDatabase.CountAsync(db, $"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'") == 0)
        {
            if (processing.IsCompleted)
            {
                await processing;
                Assert.Fail("The worker finished without waiting for the dispatcher's lock.");
            }

            Assert.True(DateTime.UtcNow < deadline, "The worker never waited for the dispatcher's lock.");
            await Task.Delay(50, Cancellation);
        }
    }

    private async Task<Guid> ReceiveDocument(byte[] pdf)
    {
        var documentId = Guid.CreateVersion7();
        await using var scope = services.CreateAsyncScope();
        var file = await scope.ServiceProvider.GetRequiredService<IDocumentStorage>()
            .SaveAsync(DemoData.ClientAId, documentId, new MemoryStream(pdf), Cancellation);
        var document = Document.Receive(
            documentId,
            new DocumentDetails("Contrato", null, null, null),
            SigningOrder.Parallel,
            expiresAt: null,
            [new NewSigner(Rut.Parse("12.345.678-5"), "Ana Pérez", Email.Parse("ana@example.com"))],
            file,
            new Actor(ActorType.Client, DemoData.ClientAId),
            DateTimeOffset.UtcNow);

        await using var db = TestDatabase.Open(connectionString, DemoData.ClientAId);
        db.Documents.Add(document);
        await db.SaveChangesAsync(Cancellation);
        return documentId;
    }

    private async Task<OutboxMessage> PendingJobOf(Guid documentId)
    {
        await using var db = TestDatabase.Open(connectionString, tenant: null);
        return await db.OutboxMessages.AsNoTracking().SingleAsync(job => job.DocumentId == documentId, Cancellation);
    }

    private async Task<OutboxMessage> LoadJob(Guid jobId)
    {
        await using var db = TestDatabase.Open(connectionString, tenant: null);
        return await db.OutboxMessages.AsNoTracking().SingleAsync(job => job.Id == jobId, Cancellation);
    }

    private async Task<Document> LoadDocument(Guid documentId)
    {
        await using var db = TestDatabase.Open(connectionString, DemoData.ClientAId);
        return await db.Documents.AsNoTracking().SingleAsync(document => document.Id == documentId, Cancellation);
    }
}
