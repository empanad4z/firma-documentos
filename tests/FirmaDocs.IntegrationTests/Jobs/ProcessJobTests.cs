using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Application.Persistence;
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
// result together with the job's completion. ADR 0004: processing the same message twice, even at the same time,
// does not change the result. ADR 0014: an unreadable PDF fails the document.
public sealed class ProcessJobTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly string storageRoot = Directory.CreateTempSubdirectory("firmadocs-jobs-").FullName;
    private readonly Hook beforePdfCheck = new();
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
            .Decorate<IPdfInspector>(inner => new PausingPdfInspector(inner, beforePdfCheck))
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
        var documentId = await services.ReceiveDocumentAsync(connectionString, TestPdfs.Valid);

        // The dispatcher locks the job and publishes it, but has not committed the SENT mark yet.
        await using var dispatcher = services.CreateAsyncScope();
        var unitOfWork = dispatcher.ServiceProvider.GetRequiredService<IUnitOfWork>();
        await using var transaction = await unitOfWork.BeginTransactionAsync(Cancellation);
        var job = Assert.Single(await dispatcher.ServiceProvider.GetRequiredService<IOutbox>().LockDueAsync(DateTimeOffset.UtcNow, 10, Cancellation));
        var message = JobMessage.From(job);

        // The worker still sees PENDING, prepares the document and waits for the dispatcher's lock to save it.
        var processing = Task.Run(() => services.ProcessAsync(message), Cancellation);
        await TestDatabase.WaitForLockWaitAsync(connectionString, processing);

        job.MarkSent(DateTimeOffset.UtcNow);
        await unitOfWork.SaveChangesAsync(Cancellation);
        await transaction.CommitAsync(Cancellation);

        Assert.Equal(JobOutcome.Completed, await processing);
        Assert.Equal(OutboxStatus.Completed, (await JobServices.JobOfAsync(connectionString, documentId)).Status);
        Assert.Equal(DocumentStatus.InProgress, (await LoadDocument(documentId)).Status);
    }

    [Fact]
    public async Task A_repeated_message_or_one_of_another_attempt_is_skipped()
    {
        var documentId = await services.ReceiveDocumentAsync(connectionString, TestPdfs.Valid);
        var message = JobMessage.From(await JobServices.JobOfAsync(connectionString, documentId));

        Assert.Equal(JobOutcome.Skipped, await services.ProcessAsync(message with { Attempt = message.Attempt + 1 }));
        Assert.Equal(JobOutcome.Completed, await services.ProcessAsync(message));
        Assert.Equal(JobOutcome.Skipped, await services.ProcessAsync(message));
        Assert.Equal(DocumentStatus.InProgress, (await LoadDocument(documentId)).Status);
    }

    [Fact]
    public async Task Two_workers_with_the_same_message_at_once_prepare_the_document_once()
    {
        // A slow worker is still running the message when another one claims it (ADR 0005): both read the document
        // in RECEIVED before either saves. The Version column lets only one save (ADR 0010).
        var documentId = await services.ReceiveDocumentAsync(connectionString, TestPdfs.Valid);
        var message = JobMessage.From(await JobServices.JobOfAsync(connectionString, documentId));
        var bothRead = new Rendezvous(2);
        beforePdfCheck.Pause = bothRead.ArriveAsync;

        var outcomes = await Races.Settle(
            Task.Run(() => services.ProcessAsync(message), Cancellation),
            Task.Run(() => services.ProcessAsync(message), Cancellation));
        beforePdfCheck.Pause = null;

        Assert.Single(outcomes, outcome => outcome.Error is null && outcome.Result == JobOutcome.Completed);
        Assert.Single(outcomes, outcome => outcome.Error is ConcurrencyConflictException);

        // The worker that lost runs it again, as SigningJobConsumer does after a conflict, and finds it done.
        Assert.Equal(JobOutcome.Skipped, await services.ProcessAsync(message));
        Assert.Equal(DocumentStatus.InProgress, (await LoadDocument(documentId)).Status);
        await using var db = TestDatabase.Open(connectionString, DemoData.ClientAId);
        Assert.Single(await db.DocumentHistory.Where(e => e.DocumentId == documentId && e.Event == HistoryEvent.DocumentPrepared).ToListAsync(Cancellation));
    }

    [Fact]
    public async Task A_message_whose_job_was_already_removed_is_skipped()
    {
        // A late repeat of a message after the dispatcher's housekeeping removed its completed job (ADR 0004).
        var documentId = await services.ReceiveDocumentAsync(connectionString, TestPdfs.Valid);
        var message = JobMessage.From(await JobServices.JobOfAsync(connectionString, documentId));
        Assert.Equal(JobOutcome.Completed, await services.ProcessAsync(message));
        await using (var db = TestDatabase.Open(connectionString, tenant: null))
        {
            await db.Database.ExecuteSqlAsync($"DELETE FROM outbox_messages WHERE id = {message.JobId}", Cancellation);
        }

        Assert.Equal(JobOutcome.Skipped, await services.ProcessAsync(message));
        Assert.Equal(DocumentStatus.InProgress, (await LoadDocument(documentId)).Status);
    }

    [Fact]
    public async Task An_unreadable_PDF_fails_the_document_and_completes_the_job()
    {
        var documentId = await services.ReceiveDocumentAsync(connectionString, TestPdfs.Truncated);
        var job = await JobServices.JobOfAsync(connectionString, documentId);

        Assert.Equal(JobOutcome.Completed, await services.ProcessAsync(JobMessage.From(job)));

        var document = await LoadDocument(documentId);
        Assert.Equal(DocumentStatus.Failed, document.Status);
        Assert.Equal(FailureReason.PdfUnreadable, document.FailureReason);
        Assert.Equal(OutboxStatus.Completed, (await JobServices.JobOfAsync(connectionString, documentId)).Status);
    }

    [Fact]
    public async Task Giving_up_fails_the_document_with_a_processing_error()
    {
        var documentId = await services.ReceiveDocumentAsync(connectionString, TestPdfs.Valid);
        var job = await JobServices.JobOfAsync(connectionString, documentId);

        Assert.Equal(JobOutcome.GivenUp, await services.ProcessAsync(JobMessage.From(job), giveUp: true));

        var document = await LoadDocument(documentId);
        Assert.Equal(DocumentStatus.Failed, document.Status);
        Assert.Equal(FailureReason.ProcessingError, document.FailureReason);
    }

    private async Task<Document> LoadDocument(Guid documentId)
    {
        await using var db = TestDatabase.Open(connectionString, DemoData.ClientAId);
        return await db.Documents.AsNoTracking().SingleAsync(document => document.Id == documentId, Cancellation);
    }
}
