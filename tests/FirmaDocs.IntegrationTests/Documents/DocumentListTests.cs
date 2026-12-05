using System.Net;
using System.Text.Json.Nodes;
using FirmaDocs.Infrastructure.Persistence.Seeding;
using static FirmaDocs.IntegrationTests.Documents.DocumentApi;

namespace FirmaDocs.IntegrationTests.Documents;

// ADR 0019: listings newest first, paged by a cursor that neither repeats nor skips a document while others arrive,
// with the total only when asked for, and filters by state, creation date and active signer. ADR 0008: a client lists
// only its own documents; support lists every client's, deleted ones included.
public sealed class DocumentListTests(PostgresFixture postgres) : IAsyncLifetime
{
    private TestSystem system = null!;

    private DocumentApi Api => system.Api;

    private DemoKeys Keys => system.Keys;

    public ValueTask InitializeAsync()
    {
        system = new TestSystem(postgres, "listings");
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => system.DisposeAsync();

    [Fact]
    public async Task Pages_follow_the_cursor_without_repeating_or_skipping_while_documents_arrive()
    {
        // The second and third documents share their creation time: the id breaks the tie.
        var created = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            if (i != 2)
            {
                system.Clock.Advance(TimeSpan.FromSeconds(1));
            }

            created.Add((await system.ReceiveAsync(Keys.ClientA)).Id);
        }

        var page = await ListAsync("/documents?limit=2&includeTotal=true");
        Assert.Equal(5, page["total"]!.GetValue<int>());
        var seen = Ids(page);

        // Newer documents arrive while the client pages: the next pages do not move.
        system.Clock.Advance(TimeSpan.FromSeconds(1));
        await system.ReceiveAsync(Keys.ClientA);
        await system.ReceiveAsync(Keys.ClientA);

        while (page["nextCursor"] is { } cursor)
        {
            page = await ListAsync($"/documents?limit=2&cursor={Uri.EscapeDataString(cursor.GetValue<string>())}");
            Assert.Null(page["total"]);
            Assert.InRange(page["items"]!.AsArray().Count, 1, 2);
            seen.AddRange(Ids(page));
        }

        Assert.Equal(5, seen.Count);
        Assert.Equal([created[4], created[3]], seen[..2]);
        Assert.Equal(new[] { created[2], created[1] }.Order(), seen[2..4].Order());
        Assert.Equal(created[0], seen[4]);
    }

    [Fact]
    public async Task Filters_by_state_creation_date_and_active_signer_and_the_total_counts_with_them()
    {
        var start = system.Clock.GetUtcNow();
        var (cancelled, _) = await system.ReceiveAsync(Keys.ClientA);
        Assert.Equal(HttpStatusCode.OK, (await Api.Post($"/documents/{cancelled}/cancel", Keys.ClientA)).StatusCode);
        system.Clock.Advance(TimeSpan.FromHours(1));
        var (other, _) = await system.ReceiveAsync(
            Keys.ClientA,
            DocumentJson(signers: """[{"rut":"15.555.555-6","name":"Otra","email":"otra@example.com","position":1}]"""));
        system.Clock.Advance(TimeSpan.FromHours(1));
        var (replaced, signers) = await system.ReceiveAsync(Keys.ClientA);
        var replacement = new { rut = "16.666.666-K", name = "Reemplazo", email = "Reemplazo@Example.com" };
        Assert.Equal(HttpStatusCode.OK, (await Api.Post($"/documents/{replaced}/signers/{signers[0]}/replace", Keys.ClientA, replacement)).StatusCode);

        Assert.Equal([cancelled], Ids(await ListAsync("/documents?status=CANCELLED")));
        Assert.Equal([replaced, other], Ids(await ListAsync("/documents?status=RECEIVED")));
        Assert.Equal([replaced, other, cancelled], Ids(await ListAsync("/documents?status=received,cancelled")));

        // Emails are stored in lowercase, so the filter finds them however either side wrote them.
        Assert.Equal([replaced, cancelled], Ids(await ListAsync("/documents?status=RECEIVED&status=CANCELLED&signerEmail=RRHH@Example.com")));
        Assert.Equal([replaced], Ids(await ListAsync("/documents?signerEmail=reemplazo@example.com")));

        var from = Uri.EscapeDataString(start.AddMinutes(30).ToString("O"));
        var to = Uri.EscapeDataString(start.AddMinutes(90).ToString("O"));
        Assert.Equal([other], Ids(await ListAsync($"/documents?createdFrom={from}&createdTo={to}")));

        // The replaced signer no longer counts; its replacement does.
        Assert.Equal([cancelled], Ids(await ListAsync("/documents?signerRut=11111111-1")));
        Assert.Equal([replaced], Ids(await ListAsync("/documents?signerRut=16.666.666-k")));

        var page = await ListAsync("/documents?status=RECEIVED&includeTotal=true&limit=1");
        Assert.Equal(2, page["total"]!.GetValue<int>());
        var item = Assert.Single(page["items"]!.AsArray())!;
        Assert.Equal(
            ["16666666-K", "12345678-5"],
            item["signers"]!.AsArray().Select(signer => signer!["rut"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Invalid_parameters_answer_400_naming_each_one()
    {
        var response = await Api.Get(
            "/documents?status=SIGNED&createdFrom=2026-12-01T00:00:00&createdTo=ayer&signerRut=11.111.111-2"
                + "&signerEmail=nadie&limit=101&cursor=abc&includeTotal=si",
            Keys.ClientA);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            ["createdFrom", "createdTo", "cursor", "includeTotal", "limit", "signerEmail", "signerRut", "status"],
            (await Json(response))["errors"]!.AsObject().Select(error => error.Key).Order());
        Assert.Equal(HttpStatusCode.BadRequest, (await Api.Get("/documents?limit=0", Keys.ClientA)).StatusCode);
        var reversed = await Api.Get("/documents?createdFrom=2026-12-02T00:00:00Z&createdTo=2026-12-01T00:00:00Z", Keys.ClientA);
        Assert.NotNull((await Json(reversed))["errors"]!["createdTo"]);
    }

    [Fact]
    public async Task Each_client_lists_only_its_own_and_support_lists_every_clients_deleted_included()
    {
        var (a, _) = await system.ReceiveAsync(Keys.ClientA);
        system.Clock.Advance(TimeSpan.FromSeconds(1));
        var (b, _) = await system.ReceiveAsync(Keys.ClientB);
        system.Clock.Advance(TimeSpan.FromSeconds(1));
        var (deleted, _) = await system.ReceiveAsync(Keys.ClientA);
        await Api.Post($"/documents/{deleted}/cancel", Keys.ClientA);
        Assert.Equal(HttpStatusCode.NoContent, (await Api.Delete($"/documents/{deleted}", Keys.ClientA)).StatusCode);

        Assert.Equal([a], Ids(await ListAsync("/documents")));
        Assert.Equal([b], Ids(await ListAsync("/documents", Keys.ClientB)));

        var all = await ListAsync("/support/documents?includeTotal=true", Keys.Support1);
        Assert.Equal([deleted, b, a], Ids(all));
        Assert.Equal(3, all["total"]!.GetValue<int>());
        var items = all["items"]!.AsArray();
        Assert.NotNull(items[0]!["deletedAt"]);
        Assert.Null(items[1]!["deletedAt"]);
        Assert.Equal(
            [DemoData.ClientAId, DemoData.ClientBId, DemoData.ClientAId],
            items.Select(item => item!["clientId"]!.GetValue<Guid>()));
        Assert.Equal([b], Ids(await ListAsync($"/support/documents?clientId={DemoData.ClientBId}", Keys.Support1)));
    }

    private async Task<JsonNode> ListAsync(string path, string? apiKey = null)
    {
        var response = await Api.Get(path, apiKey ?? Keys.ClientA);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Json(response);
    }

    private static List<Guid> Ids(JsonNode page) =>
        [.. page["items"]!.AsArray().Select(item => item!["id"]!.GetValue<Guid>())];
}
