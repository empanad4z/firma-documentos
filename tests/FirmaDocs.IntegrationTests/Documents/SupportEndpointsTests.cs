using System.Net;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Infrastructure.Persistence.Seeding;
using static FirmaDocs.IntegrationTests.Documents.DocumentApi;
using static FirmaDocs.IntegrationTests.Documents.TestSystem;

namespace FirmaDocs.IntegrationTests.Documents;

// ADR 0007: only a support key opens /support (403). ADR 0008: support sees any client's document. docs/estados.md,
// note 4: support retries what failed for the platform, before the date, with new jobs that have their own attempts
// (ADR 0005); an unreadable PDF is not retried.
public sealed class SupportEndpointsTests(PostgresFixture postgres) : IAsyncLifetime
{
    private TestSystem system = null!;

    private DocumentApi Api => system.Api;

    private DemoKeys Keys => system.Keys;

    public ValueTask InitializeAsync()
    {
        system = new TestSystem(postgres, "support");
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => system.DisposeAsync();

    [Fact]
    public async Task Only_support_keys_open_the_support_routes()
    {
        var (id, _) = await system.ReceiveAsync(Keys.ClientA);

        Assert.Equal(HttpStatusCode.Forbidden, (await Api.Get("/support/documents", Keys.ClientA)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Api.Get($"/support/documents/{id}", Keys.ClientA)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Api.Post($"/support/documents/{id}/retry", Keys.ClientA)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await system.Client.GetAsync("/support/documents", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Api.Get($"/documents/{id}", Keys.Support1)).StatusCode);
    }

    // ADR 0011: a malformed query answers 400 naming each parameter, clientId included, as in the client's listing.
    [Fact]
    public async Task An_invalid_client_id_answers_400_naming_it()
    {
        var response = await Api.Get("/support/documents?clientId=abc&limit=0", Keys.Support1);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["clientId", "limit"], (await Json(response))["errors"]!.AsObject().Select(error => error.Key).Order());
    }

    [Fact]
    public async Task Support_shows_any_clients_document_with_its_client()
    {
        var (id, _) = await system.ReceiveAsync(Keys.ClientB);

        var response = await Api.Get($"/support/documents/{id}", Keys.Support2);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var document = await Json(response);
        Assert.Equal((id, DemoData.ClientBId), (document["id"]!.GetValue<Guid>(), document["clientId"]!.GetValue<Guid>()));
        Assert.Null(document["deletedAt"]);
        Assert.Equal(["DOCUMENT_RECEIVED"], HistoryEvents(document));
        Assert.Equal(HttpStatusCode.NotFound, (await Api.Get($"/support/documents/{Guid.NewGuid()}", Keys.Support2)).StatusCode);
    }

    [Fact]
    public async Task A_failed_signature_is_retried_with_a_new_job_and_the_document_completes()
    {
        var (id, signers) = await system.PreparedAsync(Keys.ClientA, DocumentJson(signingOrder: "PARALLEL"));
        await SignAsync(id, signers[0]);
        Assert.Equal(JobOutcome.GivenUp, await system.RunJobAsync(id, signers[0], giveUp: true));
        var failed = await system.DocumentAsync(id);
        Assert.Equal(("FAILED", "PROCESSING_ERROR"), (Status(failed), failed["failureReason"]!.GetValue<string>()));
        system.Clock.Advance(TimeSpan.FromMinutes(1));

        var response = await Api.Post($"/support/documents/{id}/retry", Keys.Support1);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var retried = await Json(response);
        Assert.Equal("IN_PROGRESS", Status(retried));
        Assert.Null(retried["failureReason"]);
        Assert.Equal(["SIGNING", "PENDING"], SignerStatuses(retried));
        var entry = retried["history"]!.AsArray()[^1]!;
        Assert.Equal(("DOCUMENT_RETRIED", "SUPPORT"), (entry["event"]!.GetValue<string>(), entry["actorType"]!.GetValue<string>()));

        // A new job with its own attempts; the one that failed stays completed.
        var jobs = await system.JobsAsync(id, signers[0]);
        Assert.Equal([(OutboxStatus.Completed, 1), (OutboxStatus.Pending, 1)], jobs.Select(job => (job.Status, job.Attempt)));

        Assert.Equal(JobOutcome.Completed, await system.RunJobAsync(id, signers[0]));
        await SignAsync(id, signers[1]);
        Assert.Equal(JobOutcome.Completed, await system.RunJobAsync(id, signers[1]));
        Assert.Equal("COMPLETED", Status(await system.DocumentAsync(id)));
    }

    [Fact]
    public async Task A_failed_preparation_is_received_again_and_prepared()
    {
        var (id, _) = await system.ReceiveAsync(Keys.ClientA);
        Assert.Equal(JobOutcome.GivenUp, await system.RunJobAsync(id, giveUp: true));

        var response = await Api.Post($"/support/documents/{id}/retry", Keys.Support1);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal("RECEIVED", Status(await Json(response)));
        Assert.Equal(JobOutcome.Completed, await system.RunJobAsync(id));
        Assert.Equal("IN_PROGRESS", Status(await system.DocumentAsync(id)));
    }

    [Fact]
    public async Task Only_a_document_that_failed_for_the_platform_is_retried()
    {
        var (unreadable, _) = await system.ReceiveAsync(Keys.ClientA, pdf: TestPdfs.EncryptedWithPassword);
        await system.RunJobAsync(unreadable);
        Assert.Equal("PDF_UNREADABLE", (await system.DocumentAsync(unreadable))["failureReason"]!.GetValue<string>());
        var (received, _) = await system.ReceiveAsync(Keys.ClientA);

        await AssertConflict(Api.Post($"/support/documents/{unreadable}/retry", Keys.Support1), DocumentErrorCodes.NotRetryable);
        await AssertConflict(Api.Post($"/support/documents/{received}/retry", Keys.Support1), DocumentErrorCodes.InvalidState);
        Assert.Equal(HttpStatusCode.NotFound, (await Api.Post($"/support/documents/{Guid.NewGuid()}/retry", Keys.Support1)).StatusCode);
    }

    private async Task SignAsync(Guid documentId, Guid signerId)
    {
        var token = await system.TokenAsync(documentId, signerId);
        Assert.Equal(HttpStatusCode.Accepted, (await system.AsSigner(HttpMethod.Post, "/signer/sign", token)).StatusCode);
    }
}
