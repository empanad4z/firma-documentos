using System.Net;
using System.Net.Http.Json;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Infrastructure.Persistence.Seeding;
using FirmaDocs.IntegrationTests.Documents;
using FirmaDocs.IntegrationTests.Jobs;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig;
using static FirmaDocs.IntegrationTests.Documents.DocumentApi;

namespace FirmaDocs.IntegrationTests.Signing;

// ADR 0007 and ADR 0016: the signer acts with its token, which a new one or its expiration voids (401), and only on
// signer routes (403). docs/estados.md: when the signer can act (409). Note 6: what each actor downloads.
public sealed class SignerEndpointsTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string TokenHeader = "X-Signer-Token";

    private readonly DemoKeys keys = DemoKeys.New();
    private readonly string storageRoot = Directory.CreateTempSubdirectory("firmadocs-signer-").FullName;
    private readonly TestClock clock = new();
    private string connectionString = string.Empty;
    private WebApplicationFactory<Program>? factory;
    private HttpClient client = null!;
    private DocumentApi api = null!;
    private ServiceProvider worker = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        connectionString = postgres.NewConnectionString("api_signer");
        keys.MigrateAndSeed(connectionString);

        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:Postgres", connectionString)
            .UseSetting("Storage:Root", storageRoot)
            .ConfigureTestServices(services => services.AddSingleton<TimeProvider>(clock)));
        client = factory.CreateClient();
        api = new DocumentApi(client);

        // The worker's services over the same database and volume, with the simulated provider answering at once.
        worker = JobServices.Build(connectionString, storageRoot: storageRoot, configure: s => s.AddWorkerJobs());
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        await worker.DisposeAsync();
        if (factory is not null)
        {
            await factory.DisposeAsync();
        }

        Directory.Delete(storageRoot, recursive: true);
    }

    [Fact]
    public async Task Signers_sign_in_order_and_the_client_downloads_the_signed_copy()
    {
        var (id, signers) = await PreparedAsync("SEQUENTIAL");
        var first = await TokenAsync(id, signers[0]);

        var view = await Json(await AsSigner(HttpMethod.Get, "/signer/document", first));
        Assert.Equal(id, view["documentId"]!.GetValue<Guid>());
        Assert.Equal("IN_PROGRESS", view["status"]!.GetValue<string>());
        Assert.Equal((signers[0], "PENDING"), (view["signer"]!["id"]!.GetValue<Guid>(), view["signer"]!["status"]!.GetValue<string>()));
        Assert.Null(view["signers"]);

        var pdf = await AsSigner(HttpMethod.Get, "/signer/document/pdf", first);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);
        Assert.Equal(TestPdfs.Valid, await pdf.Content.ReadAsByteArrayAsync(Cancellation));

        var signed = await AsSigner(HttpMethod.Post, "/signer/sign", first);
        Assert.Equal(HttpStatusCode.Accepted, signed.StatusCode);
        Assert.Equal("SIGNING", (await Json(signed))["signer"]!["status"]!.GetValue<string>());
        Assert.Equal(JobOutcome.Completed, await ApplyAsync(signers[0]));

        var second = await TokenAsync(id, signers[1]);
        Assert.Equal(HttpStatusCode.Accepted, (await AsSigner(HttpMethod.Post, "/signer/sign", second)).StatusCode);
        Assert.Equal(JobOutcome.Completed, await ApplyAsync(signers[1]));

        var document = await Json(await api.Get($"/documents/{id}", keys.ClientA));
        Assert.Equal("COMPLETED", document["status"]!.GetValue<string>());
        Assert.All(document["signers"]!.AsArray(), signer =>
        {
            Assert.Equal("SIGNED", signer!["status"]!.GetValue<string>());
            Assert.StartsWith("sim_", signer["signatureReceipt"]!.GetValue<string>(), StringComparison.Ordinal);
            Assert.NotNull(signer["signedAt"]);
        });
        var history = document["history"]!.AsArray().Select(entry => entry!["event"]!.GetValue<string>()).ToList();
        Assert.Equal(2, history.Count(change => change == "SIGNATURE_APPLIED"));
        Assert.Contains("DOCUMENT_COMPLETED", history);

        var copy = await api.Get($"/documents/{id}/signed", keys.ClientA);
        Assert.Equal(HttpStatusCode.OK, copy.StatusCode);
        Assert.Equal("application/pdf", copy.Content.Headers.ContentType!.MediaType);
        Assert.Equal($"{id}-signed.pdf", copy.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
        using var signedPdf = PdfDocument.Open(await copy.Content.ReadAsByteArrayAsync(Cancellation));
        using var originalPdf = PdfDocument.Open(TestPdfs.Valid);
        Assert.Equal(originalPdf.NumberOfPages + 1, signedPdf.NumberOfPages);
        Assert.Contains("RR. HH.", signedPdf.GetPage(signedPdf.NumberOfPages).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_replaced_and_expired_tokens_answer_401()
    {
        var (id, signers) = await PreparedAsync("PARALLEL");
        var replaced = await TokenAsync(id, signers[0]);
        var current = await TokenAsync(id, signers[0]);

        Assert.Equal(HttpStatusCode.Unauthorized, (await AsSigner(HttpMethod.Get, "/signer/document", "fds_" + new string('A', 43))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await AsSigner(HttpMethod.Get, "/signer/document", "not-a-token")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await AsSigner(HttpMethod.Post, "/signer/sign", replaced)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await AsSigner(HttpMethod.Get, "/signer/document", current)).StatusCode);

        clock.Advance(TimeSpan.FromDays(1));
        var expired = await AsSigner(HttpMethod.Post, "/signer/sign", current);

        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
        Assert.Contains("expired", (await Json(expired))["detail"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("PENDING", await SignerStatusAsync(id, 0));
    }

    [Fact]
    public async Task Signer_tokens_and_API_keys_open_only_their_own_routes()
    {
        var (id, signers) = await PreparedAsync("PARALLEL");
        var token = await TokenAsync(id, signers[0]);

        var withToken = new HttpRequestMessage(HttpMethod.Get, $"/documents/{id}");
        withToken.Headers.Add(TokenHeader, token);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(withToken, Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Get("/signer/document", keys.ClientA)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/signer/document", Cancellation)).StatusCode);
    }

    [Fact]
    public async Task A_signer_acts_only_in_its_turn_once_and_before_the_expiration_date()
    {
        var (id, signers) = await PreparedAsync("SEQUENTIAL");
        var first = await TokenAsync(id, signers[0]);
        var second = await TokenAsync(id, signers[1]);

        await AssertConflict(AsSigner(HttpMethod.Post, "/signer/sign", second), DocumentErrorCodes.InvalidSignerState);
        await AssertConflict(AsSigner(HttpMethod.Get, "/signer/document/pdf", second), DocumentErrorCodes.InvalidSignerState);

        Assert.Equal(HttpStatusCode.Accepted, (await AsSigner(HttpMethod.Post, "/signer/sign", first)).StatusCode);
        await AssertConflict(AsSigner(HttpMethod.Post, "/signer/sign", first), DocumentErrorCodes.InvalidSignerState);
        await AssertConflict(AsSigner(HttpMethod.Get, "/signer/document/pdf", first), DocumentErrorCodes.InvalidSignerState);

        var (expiring, others) = await PreparedAsync("PARALLEL");
        var token = await TokenAsync(expiring, others[0]);
        await using (var db = TestDatabase.Open(connectionString, tenant: null))
        {
            var past = clock.GetUtcNow().AddMinutes(-1);
            await db.Database.ExecuteSqlAsync($"UPDATE documents SET expires_at = {past} WHERE id = {expiring}", Cancellation);
        }

        await AssertConflict(AsSigner(HttpMethod.Post, "/signer/sign", token), DocumentErrorCodes.DocumentExpired);
    }

    [Fact]
    public async Task Rejecting_needs_a_reason_and_rejects_the_document_at_once()
    {
        var (id, signers) = await PreparedAsync("PARALLEL");
        var rejecting = await TokenAsync(id, signers[0]);
        var other = await TokenAsync(id, signers[1]);

        foreach (var body in new object[] { new { }, new { reason = "  " }, new { reason = new string('x', Signer.RejectionReasonMaxLength + 1) } })
        {
            var invalid = await AsSigner(HttpMethod.Post, "/signer/reject", rejecting, body);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.NotNull((await Json(invalid))["errors"]!["reason"]);
        }

        var response = await AsSigner(HttpMethod.Post, "/signer/reject", rejecting, new { reason = "El sueldo no coincide." });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var view = await Json(response);
        Assert.Equal(("REJECTED", "REJECTED"), (view["status"]!.GetValue<string>(), view["signer"]!["status"]!.GetValue<string>()));
        var document = await Json(await api.Get($"/documents/{id}", keys.ClientA));
        Assert.Equal("El sueldo no coincide.", document["signers"]![0]!["rejectionReason"]!.GetValue<string>());
        Assert.Contains(document["history"]!.AsArray(), entry => entry!["event"]!.GetValue<string>() == "DOCUMENT_REJECTED");
        await AssertConflict(AsSigner(HttpMethod.Post, "/signer/sign", other), DocumentErrorCodes.InvalidState);
    }

    [Fact]
    public async Task The_client_downloads_the_original_in_any_state_and_the_signed_copy_only_when_completed()
    {
        var id = (await Json(await api.Send(keys.ClientA, DocumentJson())))["id"]!.GetValue<Guid>();

        var original = await api.Get($"/documents/{id}/original", keys.ClientA);
        Assert.Equal(HttpStatusCode.OK, original.StatusCode);
        Assert.Equal($"{id}.pdf", original.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
        Assert.Equal(TestPdfs.Valid, await original.Content.ReadAsByteArrayAsync(Cancellation));
        await AssertConflict(api.Get($"/documents/{id}/signed", keys.ClientA), DocumentErrorCodes.InvalidState);

        Assert.Equal(HttpStatusCode.NotFound, (await api.Get($"/documents/{id}/original", keys.ClientB)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Get($"/documents/{id}/signed", keys.ClientB)).StatusCode);
    }

    /// <summary>A document of client A with two signers, received through the API and prepared by the worker.</summary>
    private async Task<(Guid Id, Guid[] Signers)> PreparedAsync(string signingOrder)
    {
        var received = await Json(await api.Send(keys.ClientA, DocumentJson(signingOrder: signingOrder)));
        var id = received["id"]!.GetValue<Guid>();
        await using (var db = TestDatabase.Open(connectionString, tenant: null))
        {
            var job = await db.OutboxMessages.AsNoTracking()
                .SingleAsync(message => message.DocumentId == id && message.Type == JobTypes.PrepareDocument, Cancellation);
            Assert.Equal(JobOutcome.Completed, await worker.ProcessAsync(JobMessage.From(job)));
        }

        return (id, [.. received["signers"]!.AsArray().Select(signer => signer!["id"]!.GetValue<Guid>())]);
    }

    private async Task<string> TokenAsync(Guid id, Guid signerId) =>
        (await Json(await api.Post($"/documents/{id}/signers/{signerId}/token", keys.ClientA)))["token"]!.GetValue<string>();

    private async Task<JobOutcome> ApplyAsync(Guid signerId)
    {
        await using var db = TestDatabase.Open(connectionString, tenant: null);
        var job = await db.OutboxMessages.AsNoTracking().SingleAsync(message => message.SignerId == signerId, Cancellation);
        return await worker.ProcessAsync(JobMessage.From(job));
    }

    private async Task<string> SignerStatusAsync(Guid id, int index) =>
        (await Json(await api.Get($"/documents/{id}", keys.ClientA)))["signers"]![index]!["status"]!.GetValue<string>();

    private Task<HttpResponseMessage> AsSigner(HttpMethod method, string path, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add(TokenHeader, token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return client.SendAsync(request, Cancellation);
    }

    private static async Task AssertConflict(Task<HttpResponseMessage> sending, string code)
    {
        var response = await sending;
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(code, (await Json(response))["code"]!.GetValue<string>());
    }
}
