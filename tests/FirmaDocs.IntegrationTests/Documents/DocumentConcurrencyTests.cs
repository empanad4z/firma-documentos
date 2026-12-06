using System.Net;
using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Application.Mailbox;
using FirmaDocs.Application.Persistence;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Infrastructure.Pdf;
using FirmaDocs.Infrastructure.Persistence.Seeding;
using FirmaDocs.Infrastructure.Storage;
using FirmaDocs.Infrastructure.Tenancy;
using FirmaDocs.IntegrationTests.Jobs;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static FirmaDocs.IntegrationTests.Documents.DocumentApi;

namespace FirmaDocs.IntegrationTests.Documents;

// Races between requests, and between a request and the worker, made to happen in the same order on every run.
// ADR 0015: requests with the same Idempotency-Key at the same time never create a duplicate.
// ADR 0010: two operations that read the same document save only the first; the other answers 409, or the worker
// runs the job again. ADR 0016: the token, its email in the mailbox and its history entry are saved together.
// docs/estados.md, "Concurrencia": cancelling and signing at once keep only the first.
public sealed class DocumentConcurrencyTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string ConcurrencyConflict = "CONCURRENCY_CONFLICT";

    private readonly DemoKeys keys = DemoKeys.New();
    private readonly string storageRoot = Directory.CreateTempSubdirectory("firmadocs-races-").FullName;
    private readonly Hook afterPdfSaved = new();
    private readonly Hook beforeMailboxAdd = new();
    private readonly Hook beforePdfCheck = new();
    private readonly Hook afterDocumentRead = new();
    private string connectionString = string.Empty;
    private WebApplicationFactory<Program>? factory;
    private HttpClient client = null!;
    private DocumentApi api = null!;
    private ServiceProvider worker = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        connectionString = postgres.NewConnectionString("races");
        keys.MigrateAndSeed(connectionString);

        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:Postgres", connectionString)
            .UseSetting("Storage:Root", storageRoot)
            .UseSetting("DemoMailbox:Enabled", "true")
            .ConfigureTestServices(services => services
                .Decorate<IDocumentStorage>(inner => new PausingDocumentStorage(inner, afterPdfSaved))
                .Decorate<IDemoMailbox>(inner => new PausingDemoMailbox(inner, beforeMailboxAdd))
                .Decorate<IDocumentRepository>(inner => new PausingDocumentRepository(inner, afterDocumentRead))));
        client = factory.CreateClient();
        api = new DocumentApi(client);

        // The worker's services over the same database and volume.
        worker = JobServices.Build(connectionString, storageRoot: storageRoot, configure: s => s
            .AddWorkerJobs()
            .Decorate<IPdfInspector>(inner => new PausingPdfInspector(inner, beforePdfCheck)));
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        if (factory is not null)
        {
            await factory.DisposeAsync();
        }

        await worker.DisposeAsync();
        Directory.Delete(storageRoot, recursive: true);
    }

    [Fact]
    public async Task Two_requests_with_the_same_key_at_once_create_one_document_and_answer_the_same()
    {
        // Both looked up the key and found nothing before either saved. The second waits on the key's primary key,
        // fails when the first commits, removes its PDF and answers as the first did.
        var key = Guid.NewGuid().ToString();
        var bothSaved = new Rendezvous(2);
        afterPdfSaved.Pause = bothSaved.ArriveAsync;

        var responses = await Task.WhenAll(
            Task.Run(() => api.Send(keys.ClientA, DocumentJson(), idempotencyKey: key), Cancellation),
            Task.Run(() => api.Send(keys.ClientA, DocumentJson(), idempotencyKey: key), Cancellation));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Accepted, response.StatusCode));
        Assert.Equal(responses[0].Headers.Location, responses[1].Headers.Location);
        Assert.Equal((await Json(responses[0])).ToJsonString(), (await Json(responses[1])).ToJsonString());
        await AssertStored(documents: 1, pdfs: 1, idempotencyKeys: 1);
    }

    [Fact]
    public async Task Two_requests_with_the_same_key_and_different_PDFs_at_once_answer_202_and_422()
    {
        var key = Guid.NewGuid().ToString();
        var bothSaved = new Rendezvous(2);
        afterPdfSaved.Pause = bothSaved.ArriveAsync;

        var responses = await Task.WhenAll(
            Task.Run(() => api.Send(keys.ClientA, DocumentJson(), TestPdfs.Valid, key), Cancellation),
            Task.Run(() => api.Send(keys.ClientA, DocumentJson(), [.. TestPdfs.Valid, .. "\n% other"u8], key), Cancellation));

        Assert.Equal(
            [HttpStatusCode.Accepted, HttpStatusCode.UnprocessableEntity],
            responses.Select(response => response.StatusCode).Order());
        await AssertStored(documents: 1, pdfs: 1, idempotencyKeys: 1);
    }

    [Fact]
    public async Task When_the_first_request_with_a_key_fails_the_one_waiting_for_it_creates_the_document()
    {
        // The first request inserted the key and has not committed; the second waits for it. The first fails and
        // rolls back, so the key was never used (ADR 0015).
        var key = Guid.NewGuid();
        await using var first = new NpgsqlConnection(connectionString);
        await first.OpenAsync(Cancellation);
        await using var transaction = await first.BeginTransactionAsync(Cancellation);
        await using (var insert = new NpgsqlCommand(
            """
            INSERT INTO idempotency_keys (client_id, key, operation, fingerprint, response, created_at, expires_at)
            VALUES (@client, @key, 'documents.receive', repeat('a', 64), '{}', now(), now() + interval '1 day')
            """,
            first,
            transaction))
        {
            insert.Parameters.AddWithValue("client", DemoData.ClientAId);
            insert.Parameters.AddWithValue("key", key);
            await insert.ExecuteNonQueryAsync(Cancellation);
        }

        var second = Task.Run(() => api.Send(keys.ClientA, DocumentJson(), idempotencyKey: key.ToString()), Cancellation);
        await TestDatabase.WaitForLockWaitAsync(connectionString, second);
        await transaction.RollbackAsync(Cancellation);

        Assert.Equal(HttpStatusCode.Accepted, (await second).StatusCode);
        await AssertStored(documents: 1, pdfs: 1, idempotencyKeys: 1);
    }

    [Fact]
    public async Task Many_requests_with_the_same_key_at_once_create_one_document()
    {
        // Without pauses: whatever the order, every request answers the same document.
        var key = Guid.NewGuid().ToString();

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            Task.Run(() => api.Send(keys.ClientA, DocumentJson(), idempotencyKey: key), Cancellation)));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Accepted, response.StatusCode));
        Assert.Single(responses.Select(response => response.Headers.Location).Distinct());
        await AssertStored(documents: 1, pdfs: 1, idempotencyKeys: 1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_tokens_issued_at_once_save_only_the_first_and_the_other_answers_409(bool sameSigner)
    {
        // Any change to a signer changes the document's version, so even tokens for two different signers of the
        // same document conflict (ADR 0010).
        var (documentId, signerIds) = await ReceiveDocument();
        string[] paths = [TokenPath(documentId, signerIds[0]), TokenPath(documentId, signerIds[sameSigner ? 0 : 1])];
        var bothRead = new Rendezvous(2);
        beforeMailboxAdd.Pause = bothRead.ArriveAsync;

        var responses = await Task.WhenAll(paths.Select(path => Task.Run(() => api.Post(path, keys.ClientA), Cancellation)));
        beforeMailboxAdd.Pause = null;

        var winner = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        var loser = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(ConcurrencyConflict, (await Json(loser))["code"]!.GetValue<string>());

        // Only the first saved: its hash, its email and its history entry. The other left none of the three.
        var token = (await Json(winner))["token"]!.GetValue<string>();
        await using (var db = TestDatabase.Open(connectionString, DemoData.ClientAId))
        {
            var withToken = Assert.Single(await db.Set<Signer>().Where(s => s.DocumentId == documentId && s.TokenHash != null).ToListAsync(Cancellation));
            Assert.Equal(SignerToken.Hash(token), withToken.TokenHash);
            var mail = Assert.Single(await db.MailboxMessages.Where(m => m.DocumentId == documentId).ToListAsync(Cancellation));
            Assert.Equal(token, mail.Token);
            Assert.Single(await db.DocumentHistory.Where(e => e.DocumentId == documentId && e.Event == HistoryEvent.SignerTokenIssued).ToListAsync(Cancellation));
        }

        // The client asks again and gets it.
        var retry = await api.Post(paths[Array.IndexOf(responses, loser)], keys.ClientA);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
    }

    [Fact]
    public async Task A_token_issued_while_the_worker_prepares_the_document_makes_the_worker_run_the_job_again()
    {
        var (documentId, signerIds) = await ReceiveDocument();
        var message = JobMessage.From(await JobServices.JobOfAsync(connectionString, documentId));
        var workerRead = new Checkpoint();
        beforePdfCheck.Pause = workerRead.PassAsync;

        // The worker read the document in RECEIVED and is checking its PDF when the client issues a token.
        var preparing = Task.Run(() => worker.ProcessAsync(message), Cancellation);
        await workerRead.Reached;
        var issued = await api.Post(TokenPath(documentId, signerIds[0]), keys.ClientA);
        workerRead.Release();

        Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
        await Assert.ThrowsAsync<ConcurrencyConflictException>(() => preparing);
        beforePdfCheck.Pause = null;

        // The job is not lost: it was not completed, and running it again, as SigningJobConsumer does, prepares the
        // document without losing the token.
        Assert.NotEqual(OutboxStatus.Completed, (await JobServices.JobOfAsync(connectionString, documentId)).Status);
        Assert.Equal(JobOutcome.Completed, await worker.ProcessAsync(message));
        var token = (await Json(issued))["token"]!.GetValue<string>();
        var (status, signer) = await LoadDocumentAndSigner(documentId, signerIds[0]);
        Assert.Equal(DocumentStatus.InProgress, status);
        Assert.Equal(SignerStatus.Pending, signer.Status);
        Assert.Equal(SignerToken.Hash(token), signer.TokenHash);
    }

    [Fact]
    public async Task A_token_requested_while_the_worker_prepares_the_document_answers_409_and_a_retry_gets_it()
    {
        var (documentId, signerIds) = await ReceiveDocument();
        var message = JobMessage.From(await JobServices.JobOfAsync(connectionString, documentId));
        var path = TokenPath(documentId, signerIds[0]);
        var apiRead = new Checkpoint();
        beforeMailboxAdd.Pause = apiRead.PassAsync;

        // The request read the document in RECEIVED; the worker prepares it and saves first.
        var issuing = Task.Run(() => api.Post(path, keys.ClientA), Cancellation);
        await apiRead.Reached;
        Assert.Equal(JobOutcome.Completed, await worker.ProcessAsync(message));
        apiRead.Release();

        var response = await issuing;
        beforeMailboxAdd.Pause = null;
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(ConcurrencyConflict, (await Json(response))["code"]!.GetValue<string>());
        await using (var db = TestDatabase.Open(connectionString, DemoData.ClientAId))
        {
            Assert.Empty(await db.MailboxMessages.Where(m => m.DocumentId == documentId).ToListAsync(Cancellation));
        }

        var retry = await api.Post(path, keys.ClientA);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var (status, signer) = await LoadDocumentAndSigner(documentId, signerIds[0]);
        Assert.Equal(DocumentStatus.InProgress, status);
        Assert.Equal(SignerStatus.Pending, signer.Status);
        Assert.Equal(SignerToken.Hash((await Json(retry))["token"]!.GetValue<string>()), signer.TokenHash);
    }

    [Fact]
    public async Task Cancelling_and_signing_at_once_keep_only_the_first_and_the_other_answers_409()
    {
        var (documentId, signerIds) = await ReceiveDocument();
        Assert.Equal(JobOutcome.Completed, await worker.ProcessAsync(JobMessage.From(await JobServices.JobOfAsync(connectionString, documentId))));
        var token = (await Json(await api.Post(TokenPath(documentId, signerIds[0]), keys.ClientA)))["token"]!.GetValue<string>();
        var signing = new HttpRequestMessage(HttpMethod.Post, "/signer/sign");
        signing.Headers.Add("X-Signer-Token", token);
        var bothRead = new Rendezvous(2);
        afterDocumentRead.Pause = bothRead.ArriveAsync;

        var responses = await Task.WhenAll(
            Task.Run(() => client.SendAsync(signing, Cancellation), Cancellation),
            Task.Run(() => api.Post($"/documents/{documentId}/cancel", keys.ClientA), Cancellation));
        afterDocumentRead.Pause = null;

        var loser = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(ConcurrencyConflict, (await Json(loser))["code"]!.GetValue<string>());
        var (status, signer) = await LoadDocumentAndSigner(documentId, signerIds[0]);
        if (loser == responses[0])
        {
            Assert.Equal(HttpStatusCode.OK, responses[1].StatusCode);
            Assert.Equal((DocumentStatus.Cancelled, SignerStatus.Pending), (status, signer.Status));
        }
        else
        {
            Assert.Equal(HttpStatusCode.Accepted, responses[0].StatusCode);
            Assert.Equal((DocumentStatus.InProgress, SignerStatus.Signing), (status, signer.Status));
        }
    }

    // ADR 0004 and ADR 0020: the notice is saved in the change's transaction, so the cancellation that loses the race
    // leaves none.
    [Fact]
    public async Task Two_cancellations_at_once_leave_a_single_notice()
    {
        var (documentId, _) = await ReceiveDocument();
        var bothRead = new Rendezvous(2);
        afterDocumentRead.Pause = bothRead.ArriveAsync;

        var responses = await Task.WhenAll(
            Task.Run(() => api.Post($"/documents/{documentId}/cancel", keys.ClientA), Cancellation),
            Task.Run(() => api.Post($"/documents/{documentId}/cancel", keys.ClientA), Cancellation));
        afterDocumentRead.Pause = null;

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        await using var db = TestDatabase.Open(connectionString, tenant: null);
        var notice = await db.OutboxMessages.AsNoTracking()
            .SingleAsync(message => message.Kind == OutboxKind.Notice && message.DocumentId == documentId, Cancellation);
        Assert.Contains("\"status\":\"CANCELLED\"", notice.Payload, StringComparison.Ordinal);
    }

    private static string TokenPath(Guid documentId, Guid signerId) => $"/documents/{documentId}/signers/{signerId}/token";

    /// <returns>The document's id and its signers' ids in signing order.</returns>
    private async Task<(Guid DocumentId, Guid[] SignerIds)> ReceiveDocument()
    {
        var received = await Json(await api.Send(keys.ClientA, DocumentJson()));
        return (
            received["id"]!.GetValue<Guid>(),
            [.. received["signers"]!.AsArray().Select(signer => signer!["id"]!.GetValue<Guid>())]);
    }

    private async Task<(DocumentStatus Status, Signer Signer)> LoadDocumentAndSigner(Guid documentId, Guid signerId)
    {
        await using var db = TestDatabase.Open(connectionString, DemoData.ClientAId);
        var document = await db.Documents.AsNoTracking().Include(d => d.Signers).SingleAsync(d => d.Id == documentId, Cancellation);
        return (document.Status, Assert.Single(document.Signers, s => s.Id == signerId));
    }

    /// <summary>What the races left: rows in the database and files in the volume, temporary ones included.</summary>
    private async Task AssertStored(int documents, int pdfs, int idempotencyKeys)
    {
        await using var db = TestDatabase.Open(connectionString, tenant: null);
        Assert.Equal(documents, await TestDatabase.CountAsync(db, $"SELECT count(*)::int AS \"Value\" FROM documents"));
        Assert.Equal(idempotencyKeys, await TestDatabase.CountAsync(db, $"SELECT count(*)::int AS \"Value\" FROM idempotency_keys"));
        Assert.Equal(pdfs, Directory.EnumerateFiles(storageRoot, "*", SearchOption.AllDirectories).Count());
    }
}
