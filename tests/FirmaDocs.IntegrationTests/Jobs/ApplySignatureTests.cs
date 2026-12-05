using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Application.Signing;
using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Infrastructure.Persistence.Seeding;
using FirmaDocs.IntegrationTests.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FirmaDocs.IntegrationTests.Jobs;

// ADR 0005: a provider failure is retried through the outbox with growing waits, and too many deliveries fail the
// signature. ADR 0017: after 5 attempts the reason is SIGNING_PROVIDER_UNAVAILABLE. ADR 0013: two signatures saved
// at once both apply, with one provider call each and a single signed copy. docs/estados.md, "Concurrencia":
// a signature applied after a rejection is discarded.
public sealed class ApplySignatureTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly TimeSpan ProviderTimeout = TimeSpan.FromMilliseconds(500);

    private readonly string storageRoot = Directory.CreateTempSubdirectory("firmadocs-signing-").FullName;
    private readonly ScriptedSigningProvider provider = new();
    private readonly RecordingJobQueue queue = new();
    private readonly TestClock clock = new();
    private string connectionString = string.Empty;
    private ServiceProvider services = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        connectionString = postgres.NewConnectionString("signing");
        DemoKeys.New().MigrateAndSeed(connectionString);
        services = JobServices.Build(connectionString, storageRoot: storageRoot, configure: s => s
            .AddSingleton<TimeProvider>(clock)
            .AddWorkerJobs()
            .AddSingleton<ISigningProvider>(provider)
            .AddSingleton(new SigningSettings(ProviderTimeout))
            .AddSingleton<IJobQueue>(queue)
            .AddScoped<PublishPendingJobs>());
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await services.DisposeAsync();
        Directory.Delete(storageRoot, recursive: true);
    }

    [Fact]
    public async Task A_signature_is_applied_with_the_original_hash_and_the_next_signer_can_sign()
    {
        var (documentId, signers) = await SigningAsync(SigningOrder.Sequential, signers: 2, signing: 1);

        Assert.Equal(JobOutcome.Completed, await ProcessAsync(signers[0]));

        var request = Assert.Single(provider.Requests);
        var document = await DocumentAsync(documentId);
        Assert.Equal(signers[0], request.RequestId);
        Assert.Equal(document.OriginalFile.Sha256, request.DocumentSha256);
        Assert.Equal("11111111-1", request.SignerRut);
        Assert.Equal([SignerStatus.Signed, SignerStatus.Pending], InOrder(document).Select(signer => signer.Status));
        Assert.StartsWith("test_", InOrder(document)[0].SignatureReceipt, StringComparison.Ordinal);
        Assert.Equal(OutboxStatus.Completed, (await JobAsync(signers[0])).Status);
        Assert.Contains(HistoryEvent.SignatureApplied, await HistoryAsync(documentId));
    }

    [Fact]
    public async Task A_provider_failure_reschedules_the_job_and_the_dispatcher_publishes_it_when_due()
    {
        var (documentId, signers) = await SigningAsync(SigningOrder.Parallel, signers: 1, signing: 1);
        var first = JobMessage.From(await JobAsync(signers[0]));
        provider.Answer = ScriptedSigningProvider.Unavailable;

        Assert.Equal(JobOutcome.Rescheduled, await ProcessAsync(signers[0]));

        var job = await JobAsync(signers[0]);
        Assert.Equal((OutboxStatus.Pending, 2, null), (job.Status, job.Attempt, job.SentAt));
        Assert.InRange(job.AvailableAt - clock.GetUtcNow(), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(36));
        Assert.Equal(SignerStatus.Signing, (await DocumentAsync(documentId)).Signers.Single().Status);

        // The message of the first attempt, delivered again, is skipped.
        Assert.Equal(JobOutcome.Skipped, await services.ProcessAsync(first));

        await PublishAsync();
        Assert.DoesNotContain(queue.Published, message => message.SignerId == signers[0]);
        clock.Advance(TimeSpan.FromSeconds(37));
        await PublishAsync();
        var published = Assert.Single(queue.Published, message => message.SignerId == signers[0]);
        Assert.Equal((JobTypes.ApplySignature, 2), (published.Type, published.Attempt));
    }

    [Fact]
    public async Task After_five_failed_attempts_the_signature_fails_as_SIGNING_PROVIDER_UNAVAILABLE()
    {
        var (documentId, signers) = await SigningAsync(SigningOrder.Parallel, signers: 1, signing: 1);
        provider.Answer = ScriptedSigningProvider.Unavailable;

        foreach (var (attempt, wait) in new[] { (1, 30), (2, 60), (3, 120), (4, 240) })
        {
            Assert.Equal(JobOutcome.Rescheduled, await ProcessAsync(signers[0]));
            var job = await JobAsync(signers[0]);
            Assert.Equal(attempt + 1, job.Attempt);
            Assert.InRange(job.AvailableAt - clock.GetUtcNow(), TimeSpan.FromSeconds(wait), TimeSpan.FromSeconds(wait * 1.2));
        }

        Assert.Equal(JobOutcome.GivenUp, await ProcessAsync(signers[0]));

        var document = await DocumentAsync(documentId);
        Assert.Equal((DocumentStatus.Failed, FailureReason.SigningProviderUnavailable), (document.Status, document.FailureReason));
        Assert.Equal(SignerStatus.Failed, document.Signers.Single().Status);
        Assert.Equal(OutboxStatus.Completed, (await JobAsync(signers[0])).Status);
        Assert.Equal(5, provider.Requests.Count(request => request.RequestId == signers[0]));
        Assert.Contains(HistoryEvent.SignatureFailed, await HistoryAsync(documentId));
    }

    [Fact]
    public async Task A_provider_that_does_not_answer_in_time_is_rescheduled()
    {
        var (_, signers) = await SigningAsync(SigningOrder.Parallel, signers: 1, signing: 1);
        provider.Answer = ScriptedSigningProvider.Hangs;

        Assert.Equal(JobOutcome.Rescheduled, await ProcessAsync(signers[0]));

        Assert.Equal(2, (await JobAsync(signers[0])).Attempt);
    }

    [Fact]
    public async Task Too_many_deliveries_fail_the_signature_as_PROCESSING_ERROR_without_calling_the_provider()
    {
        var (documentId, signers) = await SigningAsync(SigningOrder.Parallel, signers: 1, signing: 1);

        Assert.Equal(JobOutcome.GivenUp, await ProcessAsync(signers[0], giveUp: true));

        var document = await DocumentAsync(documentId);
        Assert.Equal((DocumentStatus.Failed, FailureReason.ProcessingError), (document.Status, document.FailureReason));
        Assert.Empty(provider.Requests);
    }

    [Fact]
    public async Task Two_parallel_signatures_saved_at_once_both_apply_and_only_the_last_builds_the_signed_copy()
    {
        var (documentId, signers) = await SigningAsync(SigningOrder.Parallel, signers: 2, signing: 2);

        // Both workers read the document with the other signature still in progress, then save one after the other.
        var both = new Rendezvous(2);
        provider.BeforeAnswer.Pause = both.ArriveAsync;
        var outcomes = await Task.WhenAll(
            Task.Run(() => ProcessAsync(signers[0]), Cancellation),
            Task.Run(() => ProcessAsync(signers[1]), Cancellation));

        Assert.Equal([JobOutcome.Completed, JobOutcome.Completed], outcomes);
        Assert.Equal(2, provider.Requests.Count);
        var document = await DocumentAsync(documentId);
        Assert.Equal(DocumentStatus.Completed, document.Status);
        Assert.All(document.Signers, signer => Assert.Equal(SignerStatus.Signed, signer.Status));
        Assert.NotNull(document.SignedFile);

        // The original and one signed copy, which has the signature page.
        var files = Directory.GetFiles(Path.Combine(storageRoot, DemoData.ClientAId.ToString(), documentId.ToString()));
        Assert.Equal(2, files.Length);
        Assert.Contains(files, file => Path.GetFileNameWithoutExtension(file) == document.SignedFile.Id.ToString());
        var history = await HistoryAsync(documentId);
        Assert.Equal(2, history.Count(change => change == HistoryEvent.SignatureApplied));
        Assert.Single(history, change => change == HistoryEvent.DocumentCompleted);
    }

    [Fact]
    public async Task A_rejection_while_the_signature_is_applied_discards_it_and_interrupts_the_signer()
    {
        var (documentId, signers) = await SigningAsync(SigningOrder.Parallel, signers: 2, signing: 1);
        var providerCalled = new Checkpoint();
        provider.BeforeAnswer.Pause = providerCalled.PassAsync;

        var processing = Task.Run(() => ProcessAsync(signers[0]), Cancellation);
        await providerCalled.Reached;
        await using (var db = TestDatabase.Open(connectionString, DemoData.ClientAId))
        {
            var document = await db.Documents.Include(d => d.Signers).SingleAsync(d => d.Id == documentId, Cancellation);
            document.Reject(signers[1], "No corresponde.", new Actor(ActorType.Signer, signers[1]), clock.GetUtcNow());
            await db.SaveChangesAsync(Cancellation);
        }

        providerCalled.Release();

        Assert.Equal(JobOutcome.Completed, await processing);
        var rejected = await DocumentAsync(documentId);
        Assert.Equal(DocumentStatus.Rejected, rejected.Status);
        Assert.Equal(SignerStatus.Interrupted, InOrder(rejected)[0].Status);
        Assert.Null(InOrder(rejected)[0].SignatureReceipt);
        Assert.Equal(OutboxStatus.Completed, (await JobAsync(signers[0])).Status);
    }

    /// <summary>A document of client A, already prepared, whose first <paramref name="signing"/> signers signed.</summary>
    private async Task<(Guid DocumentId, Guid[] Signers)> SigningAsync(SigningOrder order, int signers, int signing)
    {
        var now = clock.GetUtcNow();
        var documentId = Guid.CreateVersion7(now);
        var file = await services.GetRequiredService<IDocumentStorage>()
            .SaveAsync(DemoData.ClientAId, documentId, new MemoryStream(TestPdfs.Valid), Cancellation);
        NewSigner[] all =
        [
            new(Rut.Parse("11.111.111-1"), "José Pérez", Email.Parse("jose@example.com")),
            new(Rut.Parse("12.345.678-5"), "María Núñez", Email.Parse("maria@example.com")),
        ];

        var document = Document.Receive(
            documentId,
            new DocumentDetails("Contrato", null, null, null),
            order,
            expiresAt: null,
            all[..signers],
            file,
            new Actor(ActorType.Client, DemoData.ClientAId),
            now);
        document.Prepare(Actor.System, now);
        var ids = InOrder(document).Select(signer => signer.Id).ToArray();
        foreach (var id in ids[..signing])
        {
            document.Sign(id, new Actor(ActorType.Signer, id), now);
        }

        await using var db = TestDatabase.Open(connectionString, DemoData.ClientAId);
        db.Documents.Add(document);
        await db.SaveChangesAsync(Cancellation);
        return (documentId, ids);
    }

    private async Task<JobOutcome> ProcessAsync(Guid signerId, bool giveUp = false) =>
        await services.ProcessAsync(JobMessage.From(await JobAsync(signerId)), giveUp);

    private async Task PublishAsync()
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PublishPendingJobs>().ExecuteAsync(Cancellation);
    }

    private async Task<OutboxMessage> JobAsync(Guid signerId)
    {
        await using var db = TestDatabase.Open(connectionString, tenant: null);
        return await db.OutboxMessages.AsNoTracking().SingleAsync(job => job.SignerId == signerId, Cancellation);
    }

    private async Task<Document> DocumentAsync(Guid documentId)
    {
        await using var db = TestDatabase.Open(connectionString, DemoData.ClientAId);
        return await db.Documents.AsNoTracking().Include(d => d.Signers).SingleAsync(d => d.Id == documentId, Cancellation);
    }

    private async Task<List<HistoryEvent>> HistoryAsync(Guid documentId)
    {
        await using var db = TestDatabase.Open(connectionString, DemoData.ClientAId);
        return await db.DocumentHistory.Where(entry => entry.DocumentId == documentId).Select(entry => entry.Event).ToListAsync(Cancellation);
    }

    private static List<Signer> InOrder(Document document) => [.. document.Signers.OrderBy(signer => signer.Position)];
}
