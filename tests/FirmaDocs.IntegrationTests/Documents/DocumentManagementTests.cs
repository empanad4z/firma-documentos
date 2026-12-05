using System.Net;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Infrastructure.Persistence.Seeding;
using static FirmaDocs.IntegrationTests.Documents.DocumentApi;
using static FirmaDocs.IntegrationTests.Documents.TestSystem;

namespace FirmaDocs.IntegrationTests.Documents;

// docs/estados.md: the client updates, cancels, deletes and replaces signers only where the state allows it, and
// otherwise gets 409 with a code (ADR 0010). ADR 0008: another client's document, or a deleted one, answers 404, and
// support still sees a deleted one. ADR 0011: a malformed request answers 400 naming each field.
public sealed class DocumentManagementTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly object Replacement = new { rut = "15.555.555-6", name = " Jefa de RR. HH. ", email = "jefa@example.com" };

    private TestSystem system = null!;

    private DocumentApi Api => system.Api;

    private DemoKeys Keys => system.Keys;

    public ValueTask InitializeAsync()
    {
        system = new TestSystem(postgres, "management");
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => system.DisposeAsync();

    [Fact]
    public async Task Another_clients_document_answers_404_on_every_route_and_is_not_listed()
    {
        var (id, signers) = await system.ReceiveAsync(Keys.ClientA);
        var other = Keys.ClientB;

        Assert.Equal(HttpStatusCode.NotFound, (await Api.Patch($"/documents/{id}", other, """{"title":"Ajeno"}""")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Api.Post($"/documents/{id}/cancel", other)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Api.Delete($"/documents/{id}", other)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Api.Post($"/documents/{id}/signers/{signers[0]}/replace", other, Replacement)).StatusCode);
        Assert.Empty((await Json(await Api.Get("/documents", other)))["items"]!.AsArray());

        var document = await system.DocumentAsync(id);
        Assert.Equal(("RECEIVED", "Contrato laboral"), (Status(document), document["title"]!.GetValue<string>()));
    }

    [Fact]
    public async Task An_update_changes_only_the_fields_sent_and_null_clears_one()
    {
        var (id, _) = await system.ReceiveAsync(Keys.ClientA);
        system.Clock.Advance(TimeSpan.FromMinutes(1));

        var response = await Api.Patch(
            $"/documents/{id}",
            Keys.ClientA,
            """{"title":"  Contrato indefinido ","description":null,"metadata":{"z":1,"a":{"c":2,"b":3}}}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var document = await Json(response);
        Assert.Equal("Contrato indefinido", document["title"]!.GetValue<string>());
        Assert.Null(document["description"]);
        Assert.Equal("Contrato", document["documentType"]!.GetValue<string>());
        // metadata is replaced whole, not merged: the original keys (employeeId, area, contract) are gone.
        Assert.Equal("""{"a":{"b":3,"c":2},"z":1}""", document["metadata"]!.ToJsonString());
        Assert.Equal(["DOCUMENT_RECEIVED", "DOCUMENT_UPDATED"], HistoryEvents(document));
    }

    [Fact]
    public async Task An_invalid_update_answers_400_naming_the_field()
    {
        var (id, _) = await system.ReceiveAsync(Keys.ClientA);

        foreach (var (body, field) in new[]
        {
            ("{}", "body"),
            ("[]", "body"),
            ("not json", "body"),
            ("""{"title":null}""", "title"),
            ("""{"title":"   "}""", "title"),
            ("""{"description":5}""", "description"),
            ("""{"metadata":"texto"}""", "metadata"),
            ("""{"expiresAt":"2099-01-01T00:00:00Z"}""", "expiresAt"),
            ("""{"signers":[]}""", "signers"),
        })
        {
            var response = await Api.Patch($"/documents/{id}", Keys.ClientA, body);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.NotNull((await Json(response))["errors"]![field]);
        }

        Assert.Equal(["DOCUMENT_RECEIVED"], HistoryEvents(await system.DocumentAsync(id)));
    }

    [Fact]
    public async Task A_document_is_cancelled_once_and_deleted_only_when_finished()
    {
        var (id, _) = await system.ReceiveAsync(Keys.ClientA);
        await AssertConflict(Api.Delete($"/documents/{id}", Keys.ClientA), DocumentErrorCodes.InvalidState);
        system.Clock.Advance(TimeSpan.FromMinutes(1));

        var cancelled = await Api.Post($"/documents/{id}/cancel", Keys.ClientA);

        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        Assert.Equal("CANCELLED", Status(await Json(cancelled)));
        await AssertConflict(Api.Post($"/documents/{id}/cancel", Keys.ClientA), DocumentErrorCodes.InvalidState);
        await AssertConflict(Api.Patch($"/documents/{id}", Keys.ClientA, """{"title":"Tarde"}"""), DocumentErrorCodes.InvalidState);

        // The preparation that was waiting finds it cancelled and does nothing.
        Assert.Equal(JobOutcome.Completed, await system.RunJobAsync(id));
        Assert.Equal("CANCELLED", Status(await system.DocumentAsync(id)));
        system.Clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(HttpStatusCode.NoContent, (await Api.Delete($"/documents/{id}", Keys.ClientA)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await Api.Get($"/documents/{id}", Keys.ClientA)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Api.Get($"/documents/{id}/original", Keys.ClientA)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Api.Delete($"/documents/{id}", Keys.ClientA)).StatusCode);
        Assert.Empty((await Json(await Api.Get("/documents", Keys.ClientA)))["items"]!.AsArray());

        // Support still sees it, with its client and when it was deleted.
        var seen = await Json(await Api.Get($"/support/documents/{id}", Keys.Support1));
        Assert.Equal(DemoData.ClientAId, seen["clientId"]!.GetValue<Guid>());
        Assert.NotNull(seen["deletedAt"]);
        Assert.Equal(["DOCUMENT_RECEIVED", "DOCUMENT_CANCELLED", "DOCUMENT_DELETED"], HistoryEvents(seen));
    }

    // "Cancelar con una firma en curso": the signature ends INTERRUPTED and the worker discards its result.
    [Fact]
    public async Task Cancelling_interrupts_a_signature_in_progress_and_the_worker_discards_it()
    {
        var (id, signers) = await system.PreparedAsync(Keys.ClientA, DocumentJson(signingOrder: "PARALLEL"));
        var token = await system.TokenAsync(id, signers[0]);
        Assert.Equal(HttpStatusCode.Accepted, (await system.AsSigner(HttpMethod.Post, "/signer/sign", token)).StatusCode);

        var cancelled = await Json(await Api.Post($"/documents/{id}/cancel", Keys.ClientA));

        Assert.Equal("CANCELLED", Status(cancelled));
        Assert.Equal(["INTERRUPTED", "PENDING"], SignerStatuses(cancelled));
        Assert.Equal(JobOutcome.Completed, await system.RunJobAsync(id, signers[0]));
        var document = await system.DocumentAsync(id);
        Assert.Equal(["INTERRUPTED", "PENDING"], SignerStatuses(document));
        Assert.Null(document["signers"]![0]!["signatureReceipt"]);
        Assert.DoesNotContain("SIGNATURE_APPLIED", HistoryEvents(document));
    }

    // docs/estados.md, note 2: the new signer takes the position and state; the replaced one keeps its token, which
    // still authenticates (ADR 0016) but can no longer act.
    [Fact]
    public async Task A_replaced_signer_hands_over_its_turn_and_its_token_no_longer_acts()
    {
        var (id, signers) = await system.PreparedAsync(Keys.ClientA);
        var replacedToken = await system.TokenAsync(id, signers[0]);
        // Signers in the same position are shown in creation order.
        system.Clock.Advance(TimeSpan.FromMinutes(1));

        var response = await Api.Post($"/documents/{id}/signers/{signers[0]}/replace", Keys.ClientA, Replacement);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var replacement = await Json(response);
        var replacementId = replacement["id"]!.GetValue<Guid>();
        Assert.Equal(
            ("15555555-6", "Jefa de RR. HH.", "PENDING", 1),
            (replacement["rut"]!.GetValue<string>(), replacement["name"]!.GetValue<string>(),
                replacement["status"]!.GetValue<string>(), replacement["position"]!.GetValue<int>()));

        var document = await system.DocumentAsync(id);
        var replaced = document["signers"]!.AsArray().Single(signer => signer!["id"]!.GetValue<Guid>() == signers[0])!;
        Assert.Equal("REPLACED", replaced["status"]!.GetValue<string>());
        Assert.Equal(replacementId, replaced["replacedBy"]!.GetValue<Guid>());
        Assert.Contains("SIGNER_REPLACED", HistoryEvents(document));

        await AssertConflict(system.AsSigner(HttpMethod.Post, "/signer/sign", replacedToken), DocumentErrorCodes.InvalidSignerState);

        var token = await system.TokenAsync(id, replacementId);
        Assert.Equal(HttpStatusCode.Accepted, (await system.AsSigner(HttpMethod.Post, "/signer/sign", token)).StatusCode);
        Assert.Equal(JobOutcome.Completed, await system.RunJobAsync(id, replacementId));
        Assert.Equal(["REPLACED", "SIGNED", "PENDING"], SignerStatuses(await system.DocumentAsync(id)));
    }

    // REPLACED is final (docs/estados.md, "Estados"): the preparation enables only WAITING signers. Enabling the
    // replaced one again would also clash with its replacement in the unique position index, which excludes only
    // REPLACED signers, so saving here checks that too.
    [Fact]
    public async Task A_signer_replaced_before_the_preparation_stays_replaced()
    {
        var (id, signers) = await system.ReceiveAsync(Keys.ClientA);
        system.Clock.Advance(TimeSpan.FromMinutes(1));
        var replaced = await Api.Post($"/documents/{id}/signers/{signers[0]}/replace", Keys.ClientA, Replacement);
        Assert.Equal("WAITING", (await Json(replaced))["status"]!.GetValue<string>());

        Assert.Equal(JobOutcome.Completed, await system.RunJobAsync(id));

        var document = await system.DocumentAsync(id);
        Assert.Equal("IN_PROGRESS", Status(document));
        Assert.Equal(["REPLACED", "PENDING", "WAITING"], SignerStatuses(document));
    }

    [Fact]
    public async Task A_replacement_is_validated_and_cannot_repeat_another_active_signers_rut()
    {
        var (id, signers) = await system.ReceiveAsync(Keys.ClientA);
        var path = $"/documents/{id}/signers/{signers[0]}/replace";

        var invalid = await Api.Post(path, Keys.ClientA, new { rut = "15.555.555-5", name = "", email = "nadie" });

        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var errors = (await Json(invalid))["errors"]!.AsObject();
        Assert.Equal(["email", "name", "rut"], errors.Select(error => error.Key).Order());

        // The second signer's RUT; the replaced signer's own RUT is allowed, to fix a name or an email.
        await AssertConflict(
            Api.Post(path, Keys.ClientA, new { rut = "12.345.678-5", name = "Otra", email = "otra@example.com" }),
            DocumentErrorCodes.DuplicateSigner);
        Assert.Equal(
            HttpStatusCode.OK,
            (await Api.Post(path, Keys.ClientA, new { rut = "11.111.111-1", name = "Trabajador", email = "correcto@example.com" })).StatusCode);

        await AssertConflict(Api.Post(path, Keys.ClientA, Replacement), DocumentErrorCodes.InvalidSignerState);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await Api.Post($"/documents/{id}/signers/{Guid.NewGuid()}/replace", Keys.ClientA, Replacement)).StatusCode);
    }
}
