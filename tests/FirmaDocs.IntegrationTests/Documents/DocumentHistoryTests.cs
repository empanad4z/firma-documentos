using System.Net;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Infrastructure.Persistence;
using FirmaDocs.Infrastructure.Persistence.Seeding;
using Microsoft.EntityFrameworkCore;
using static FirmaDocs.IntegrationTests.Documents.DocumentApi;
using static FirmaDocs.IntegrationTests.Documents.TestSystem;

namespace FirmaDocs.IntegrationTests.Documents;

// ADR 0010: every change leaves its history entry, and the history keeps the order the changes happened in. The clock
// stays still here, so every entry has the same time and only the document's version, which each entry keeps, orders
// them.
public sealed class DocumentHistoryTests(PostgresFixture postgres) : IAsyncLifetime
{
    private TestSystem system = null!;

    private DocumentApi Api => system.Api;

    private DemoKeys Keys => system.Keys;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        system = new TestSystem(postgres, "history");
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => system.DisposeAsync();

    [Fact]
    public async Task Changes_at_the_same_moment_are_listed_in_the_order_they_happened()
    {
        var (id, _) = await system.ReceiveAsync(Keys.ClientA);
        Assert.Equal(HttpStatusCode.OK, (await Api.Patch($"/documents/{id}", Keys.ClientA, """{"title":"Contrato indefinido"}""")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Api.Post($"/documents/{id}/cancel", Keys.ClientA)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Api.Delete($"/documents/{id}", Keys.ClientA)).StatusCode);

        var document = await Json(await Api.Get($"/support/documents/{id}", Keys.Support1));

        Assert.Equal(["DOCUMENT_RECEIVED", "DOCUMENT_UPDATED", "DOCUMENT_CANCELLED", "DOCUMENT_DELETED"], HistoryEvents(document));
        Assert.Single(document["history"]!.AsArray().Select(entry => entry!["occurredAt"]!.GetValue<DateTimeOffset>()).Distinct());
        await AssertOneEntryPerVersionAsync(id, versions: 4);
    }

    // The last signature and the completion it causes are saved together, so they always share the moment.
    [Fact]
    public async Task The_last_signature_is_listed_before_the_completion_it_causes()
    {
        var (id, signers) = await system.PreparedAsync(
            Keys.ClientA, DocumentJson(signers: """[{"rut":"11.111.111-1","name":"Trabajador","email":"trabajador@example.com","position":1}]"""));
        var token = await system.TokenAsync(id, signers[0]);
        Assert.Equal(HttpStatusCode.Accepted, (await system.AsSigner(HttpMethod.Post, "/signer/sign", token)).StatusCode);
        Assert.Equal(JobOutcome.Completed, await system.RunJobAsync(id, signers[0]));

        var document = await system.DocumentAsync(id);

        Assert.Equal("COMPLETED", Status(document));
        Assert.Equal(
            ["DOCUMENT_RECEIVED", "DOCUMENT_PREPARED", "SIGNER_TOKEN_ISSUED", "SIGNATURE_REQUESTED", "SIGNATURE_APPLIED", "DOCUMENT_COMPLETED"],
            HistoryEvents(document));
        await AssertOneEntryPerVersionAsync(id, versions: 6);
    }

    // In the database: one entry for each version of the document, from 1 to its current one.
    private async Task AssertOneEntryPerVersionAsync(Guid documentId, int versions)
    {
        await using var db = TestDatabase.Open(system.ConnectionString, DemoData.ClientAId);
        var entries = await db.DocumentHistory
            .Where(entry => entry.DocumentId == documentId)
            .OrderBy(entry => entry.Version)
            .Select(entry => entry.Version)
            .ToListAsync(Cancellation);
        var current = await db.Documents
            .IgnoreQueryFilters([FirmaDocsDbContext.DeletedFilter])
            .Where(document => document.Id == documentId)
            .Select(document => document.Version)
            .SingleAsync(Cancellation);

        Assert.Equal(Enumerable.Range(1, versions), entries);
        Assert.Equal(versions, current);
    }
}
