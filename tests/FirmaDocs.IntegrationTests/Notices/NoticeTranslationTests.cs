using System.Net;
using System.Text.Json.Nodes;
using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Application.Notices;
using FirmaDocs.Dispatcher;
using FirmaDocs.Infrastructure.Persistence.Seeding;
using FirmaDocs.IntegrationTests.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FirmaDocs.IntegrationTests.Documents.DocumentApi;

namespace FirmaDocs.IntegrationTests.Notices;

// ADR 0020: each change with a notice in docs/estados.md leaves a "document.status_changed" notice in the outbox, and
// each applied signature a "signature.applied" one, with the version the change leaves the document in. Receiving,
// issuing a token, updating and replacing a signer do not notify. ADR 0004: the notices are saved with the change.
public sealed class NoticeTranslationTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly object Replacement = new { rut = "15.555.555-6", name = "Jefa de RR. HH.", email = "jefa@example.com" };

    private TestSystem system = null!;

    private DemoKeys Keys => system.Keys;

    private DocumentApi Api => system.Api;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        // The dispatcher's expiration check, next to the worker's services.
        system = new TestSystem(postgres, "notices", services => services
            .AddScoped<ExpireDocument>()
            .AddSingleton(new ExpirationSettings(ExpirationSettings.DefaultInterval))
            .AddSingleton<ExpirationCheck>());
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => system.DisposeAsync();

    [Fact]
    public async Task A_flow_in_order_notifies_its_state_changes_and_each_applied_signature_and_nothing_else()
    {
        var (id, signers) = await system.ReceiveAsync(Keys.ClientA);
        await system.TokenAsync(id, signers[0]);
        Assert.Empty(await NoticesAsync(id));

        Assert.Equal(JobOutcome.Completed, await system.RunJobAsync(id));
        Assert.Equal(HttpStatusCode.OK, (await Api.Patch($"/documents/{id}", Keys.ClientA, """{"title":"Contrato indefinido"}""")).StatusCode);
        var firstToken = await system.TokenAsync(id, signers[0]);
        Assert.Equal(HttpStatusCode.Accepted, (await system.AsSigner(HttpMethod.Post, "/signer/sign", firstToken)).StatusCode);
        Assert.Equal(["document.status_changed RECEIVED -> IN_PROGRESS"], Describe(await NoticesAsync(id)));

        Assert.Equal(JobOutcome.Completed, await system.RunJobAsync(id, signers[0]));
        var replacement = await Json(await Api.Post($"/documents/{id}/signers/{signers[1]}/replace", Keys.ClientA, Replacement));
        var replacementId = replacement["id"]!.GetValue<Guid>();
        var secondToken = await system.TokenAsync(id, replacementId);
        Assert.Equal(HttpStatusCode.Accepted, (await system.AsSigner(HttpMethod.Post, "/signer/sign", secondToken)).StatusCode);
        Assert.Equal(JobOutcome.Completed, await system.RunJobAsync(id, replacementId));

        var notices = await NoticesAsync(id);
        Assert.Equal(
            [
                "document.status_changed RECEIVED -> IN_PROGRESS",
                $"signature.applied {signers[0]}",
                $"signature.applied {replacementId}",
                "document.status_changed IN_PROGRESS -> COMPLETED",
            ],
            Describe(notices));

        // Every notice carries a different, growing version, and the last one is the version the detail shows.
        var versions = notices.Select(Version).ToList();
        Assert.Equal(versions.Order().Distinct(), versions);
        Assert.Equal(versions[^1], (await system.DocumentAsync(id))["version"]!.GetValue<int>());
    }

    [Fact]
    public async Task A_notice_is_brief_and_written_as_the_api_writes()
    {
        var (id, _) = await system.PreparedAsync(Keys.ClientA);

        var stored = Assert.Single(await NoticeRowsAsync(id));

        Assert.Equal(OutboxKind.Notice, stored.Kind);
        Assert.Equal(NoticeTypes.DocumentStatusChanged, stored.Type);
        Assert.Equal(DemoData.ClientAId, stored.ClientId);
        Assert.Equal((OutboxStatus.Pending, 0), (stored.Status, stored.Attempt));
        var notice = JsonNode.Parse(stored.Payload!)!.AsObject();
        Assert.Equal(["type", "timestamp", "data"], notice.Select(property => property.Key));
        Assert.Equal("document.status_changed", notice["type"]!.GetValue<string>());
        Assert.EndsWith("Z", notice["timestamp"]!.GetValue<string>(), StringComparison.Ordinal);
        var data = notice["data"]!.AsObject();
        Assert.Equal(["documentId", "version", "previousStatus", "status", "failureReason"], data.Select(property => property.Key));
        Assert.Equal(id, data["documentId"]!.GetValue<Guid>());
        Assert.Equal(2, data["version"]!.GetValue<int>());
        Assert.Null(data["failureReason"]);

        // The detail's time of the change, to the microsecond, as the history keeps it.
        var prepared = (await system.DocumentAsync(id))["history"]!.AsArray()[^1]!;
        Assert.Equal(
            prepared["occurredAt"]!.GetValue<DateTimeOffset>(),
            notice["timestamp"]!.GetValue<DateTimeOffset>());

        // No personal data leaves the platform: no RUT, name or email of the signers.
        Assert.DoesNotContain("11111111", stored.Payload, StringComparison.Ordinal);
        Assert.DoesNotContain("@example.com", stored.Payload, StringComparison.Ordinal);
        Assert.DoesNotContain("Trabajador", stored.Payload, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelling_rejecting_and_expiring_notify()
    {
        var (cancelled, _) = await system.ReceiveAsync(Keys.ClientA);
        Assert.Equal(HttpStatusCode.OK, (await Api.Post($"/documents/{cancelled}/cancel", Keys.ClientA)).StatusCode);

        var (rejected, signers) = await system.PreparedAsync(Keys.ClientA, DocumentJson(signingOrder: "PARALLEL"));
        var token = await system.TokenAsync(rejected, signers[1]);
        Assert.Equal(HttpStatusCode.OK, (await system.AsSigner(HttpMethod.Post, "/signer/reject", token, new { reason = "El sueldo no coincide." })).StatusCode);

        var (expired, _) = await system.ReceiveAsync(Keys.ClientB, DocumentJson(expiresAt: system.Clock.GetUtcNow().AddHours(1).ToString("O")));
        system.Clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));
        Assert.Equal(1, (await system.Worker.GetRequiredService<ExpirationCheck>().ExpireDueAsync(Cancellation)).Expired);

        Assert.Equal(["document.status_changed RECEIVED -> CANCELLED"], Describe(await NoticesAsync(cancelled)));
        Assert.Equal(
            ["document.status_changed RECEIVED -> IN_PROGRESS", "document.status_changed IN_PROGRESS -> REJECTED"],
            Describe(await NoticesAsync(rejected)));
        Assert.Equal(["document.status_changed RECEIVED -> EXPIRED"], Describe(await NoticesAsync(expired)));
        Assert.Equal(DemoData.ClientBId, Assert.Single(await NoticeRowsAsync(expired)).ClientId);
    }

    [Fact]
    public async Task Failing_notifies_with_the_reason_and_a_retry_notifies_its_return()
    {
        var (unreadable, _) = await system.ReceiveAsync(Keys.ClientA, pdf: TestPdfs.EncryptedWithPassword);
        // The job is done; the document is FAILED with PDF_UNREADABLE, which is not retried (ADR 0014).
        Assert.Equal(JobOutcome.Completed, await system.RunJobAsync(unreadable));

        var (retried, _) = await system.ReceiveAsync(Keys.ClientA);
        Assert.Equal(JobOutcome.GivenUp, await system.RunJobAsync(retried, giveUp: true));
        Assert.Equal(HttpStatusCode.Accepted, (await Api.Post($"/support/documents/{retried}/retry", Keys.Support1)).StatusCode);

        var failed = Assert.Single(await NoticesAsync(unreadable));
        Assert.Equal("document.status_changed RECEIVED -> FAILED", Describe([failed])[0]);
        Assert.Equal("PDF_UNREADABLE", failed["data"]!["failureReason"]!.GetValue<string>());

        var notices = await NoticesAsync(retried);
        Assert.Equal(
            ["document.status_changed RECEIVED -> FAILED", "document.status_changed FAILED -> RECEIVED"],
            Describe(notices));
        Assert.Equal("PROCESSING_ERROR", notices[0]["data"]!["failureReason"]!.GetValue<string>());
        Assert.Null(notices[1]["data"]!["failureReason"]);
    }

    // "En paralelo, falla una firma mientras otra está en curso": the second failure finds the document FAILED, so
    // its state does not change and there is nothing to notify.
    [Fact]
    public async Task A_second_signature_failing_while_the_document_is_failed_does_not_notify_again()
    {
        var (id, signers) = await system.PreparedAsync(Keys.ClientA, DocumentJson(signingOrder: "PARALLEL"));
        foreach (var signer in signers)
        {
            var token = await system.TokenAsync(id, signer);
            Assert.Equal(HttpStatusCode.Accepted, (await system.AsSigner(HttpMethod.Post, "/signer/sign", token)).StatusCode);
        }

        Assert.Equal(JobOutcome.GivenUp, await system.RunJobAsync(id, signers[0], giveUp: true));
        Assert.Equal(JobOutcome.GivenUp, await system.RunJobAsync(id, signers[1], giveUp: true));

        Assert.Equal(["FAILED", "FAILED"], SignerStatusesOf(await system.DocumentAsync(id)));
        Assert.Equal(
            ["document.status_changed RECEIVED -> IN_PROGRESS", "document.status_changed IN_PROGRESS -> FAILED"],
            Describe(await NoticesAsync(id)));
    }

    private static IEnumerable<string> SignerStatusesOf(JsonNode document) => TestSystem.SignerStatuses(document);

    private static int Version(JsonNode notice) => notice["data"]!["version"]!.GetValue<int>();

    private static List<string> Describe(IEnumerable<JsonNode> notices) =>
    [
        .. notices.Select(notice =>
        {
            var type = notice["type"]!.GetValue<string>();
            var data = notice["data"]!;
            return type == NoticeTypes.SignatureApplied
                ? $"{type} {data["signerId"]!.GetValue<Guid>()}"
                : $"{type} {data["previousStatus"]!.GetValue<string>()} -> {data["status"]!.GetValue<string>()}";
        }),
    ];

    /// <summary>The document's notices, by version: those saved together share their time and have no fixed order.</summary>
    private async Task<List<JsonNode>> NoticesAsync(Guid documentId) =>
        [.. (await NoticeRowsAsync(documentId)).Select(row => JsonNode.Parse(row.Payload!)!).OrderBy(Version)];

    private async Task<List<OutboxMessage>> NoticeRowsAsync(Guid documentId)
    {
        await using var db = TestDatabase.Open(system.ConnectionString, tenant: null);
        return await db.OutboxMessages.AsNoTracking()
            .Where(message => message.Kind == OutboxKind.Notice && message.DocumentId == documentId)
            .ToListAsync(Cancellation);
    }
}
