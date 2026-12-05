using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Application.Persistence;
using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Infrastructure.Persistence;
using FirmaDocs.Infrastructure.Persistence.Seeding;
using FirmaDocs.Infrastructure.Tenancy;
using FirmaDocs.IntegrationTests.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FirmaDocs.IntegrationTests;

// ADR 0004: a change and its outbox messages are saved together or not at all.
// ADR 0008: each client sees only its documents, and without a current client nothing is visible.
// ADR 0010: the Version column stops a second save of the same document, which answers a concurrency conflict.
public sealed class DocumentPersistenceTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    private string connectionString = string.Empty;

    public ValueTask InitializeAsync()
    {
        connectionString = postgres.NewConnectionString("documents");
        DemoKeys.New().MigrateAndSeed(connectionString);
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Receiving_a_document_saves_its_history_and_its_prepare_job_with_it()
    {
        var document = NewDocument(DemoData.ClientAId);

        await using (var db = Open(DemoData.ClientAId))
        {
            db.Documents.Add(document);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var check = Open(DemoData.ClientAId);
        var entry = Assert.Single(check.DocumentHistory.Where(e => e.DocumentId == document.Id));
        Assert.Equal(HistoryEvent.DocumentReceived, entry.Event);
        Assert.Equal(ActorType.Client, entry.ActorType);
        Assert.Equal(DemoData.ClientAId, entry.ActorId);
        var job = Assert.Single(check.OutboxMessages.Where(m => m.DocumentId == document.Id));
        Assert.Equal(JobTypes.PrepareDocument, job.Type);
        Assert.Equal(OutboxStatus.Pending, job.Status);
        Assert.Equal(DemoData.ClientAId, job.ClientId);
    }

    [Fact]
    public async Task A_failed_save_leaves_neither_the_document_nor_its_job()
    {
        // A client that does not exist breaks the foreign key, so the transaction fails after the outbox insert.
        var unknownClient = Guid.NewGuid();

        await using (var db = Open(unknownClient))
        {
            db.Documents.Add(NewDocument(unknownClient));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(TestContext.Current.CancellationToken));
        }

        await using var check = Open(tenant: null);
        Assert.Equal(0, await Count(check, $"SELECT count(*)::int AS \"Value\" FROM documents"));
        Assert.Equal(0, await Count(check, $"SELECT count(*)::int AS \"Value\" FROM document_history"));
        Assert.Equal(0, await Count(check, $"SELECT count(*)::int AS \"Value\" FROM outbox_messages"));
    }

    [Fact]
    public async Task Each_client_sees_only_its_own_documents()
    {
        var document = NewDocument(DemoData.ClientAId);
        await using (var db = Open(DemoData.ClientAId))
        {
            db.Documents.Add(document);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var owner = Open(DemoData.ClientAId);
        await using var other = Open(DemoData.ClientBId);
        await using var nobody = Open(tenant: null);

        Assert.NotNull(await owner.Documents.SingleOrDefaultAsync(d => d.Id == document.Id, TestContext.Current.CancellationToken));
        Assert.Null(await other.Documents.SingleOrDefaultAsync(d => d.Id == document.Id, TestContext.Current.CancellationToken));
        Assert.Empty(other.DocumentHistory);
        Assert.Empty(nobody.Documents);
        Assert.Empty(nobody.DocumentHistory);
    }

    // Saved as the application does, so the conflict is the one the API answers with 409 and the worker retries,
    // whether the Version check or the history's unique version finds it first.
    [Fact]
    public async Task Only_the_first_of_two_saves_of_the_same_document_is_committed()
    {
        var document = NewDocument(DemoData.ClientAId);
        await using (var db = Open(DemoData.ClientAId))
        {
            db.Documents.Add(document);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var services = JobServices.Build(connectionString, configure: s => s.AddJobTenant());
        await using var first = ScopeOf(services, DemoData.ClientAId);
        await using var second = ScopeOf(services, DemoData.ClientAId);
        var firstCopy = await Find(first, document.Id);
        var secondCopy = await Find(second, document.Id);

        firstCopy.Prepare(Actor.System, Now.AddSeconds(1));
        await first.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(TestContext.Current.CancellationToken);

        secondCopy.FailPreparation(FailureReason.PdfUnreadable, Actor.System, Now.AddSeconds(1));
        await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => second.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(TestContext.Current.CancellationToken));

        await using var check = Open(DemoData.ClientAId);
        Assert.Equal(DocumentStatus.InProgress, (await Load(check, document.Id)).Status);
        Assert.Equal(
            [HistoryEvent.DocumentReceived, HistoryEvent.DocumentPrepared],
            await check.DocumentHistory.Where(e => e.DocumentId == document.Id).OrderBy(e => e.Version).Select(e => e.Event).ToListAsync(TestContext.Current.CancellationToken));
    }

    private static Document NewDocument(Guid clientId) =>
        Document.Receive(
            Guid.CreateVersion7(),
            new DocumentDetails("Contrato", null, null, """{"ref":"CT-1"}"""),
            SigningOrder.Parallel,
            expiresAt: null,
            [new NewSigner(Rut.Parse("12.345.678-5"), "Ana Pérez", Email.Parse("ana@example.com"))],
            new DocumentFile(Guid.CreateVersion7(), new string('a', DocumentFile.Sha256Length), 1024),
            new Actor(ActorType.Client, clientId),
            Now);

    private static AsyncServiceScope ScopeOf(ServiceProvider services, Guid clientId)
    {
        var scope = services.CreateAsyncScope();
        scope.ServiceProvider.SetJobClient(clientId);
        return scope;
    }

    private static async Task<Document> Find(AsyncServiceScope scope, Guid id) =>
        await scope.ServiceProvider.GetRequiredService<IDocumentRepository>().FindAsync(id, TestContext.Current.CancellationToken)
        ?? throw new InvalidOperationException("The document is not there.");

    private static Task<Document> Load(FirmaDocsDbContext db, Guid id) =>
        db.Documents.Include(d => d.Signers).SingleAsync(d => d.Id == id, TestContext.Current.CancellationToken);

    private static Task<int> Count(FirmaDocsDbContext db, FormattableString sql) => TestDatabase.CountAsync(db, sql);

    private FirmaDocsDbContext Open(Guid? tenant) => TestDatabase.Open(connectionString, tenant);
}
