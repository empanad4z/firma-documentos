using System.Net;
using System.Net.Http.Json;
using FirmaDocs.IntegrationTests.Documents;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;
using static FirmaDocs.IntegrationTests.Batches.BatchApi;
using static FirmaDocs.IntegrationTests.Documents.DocumentApi;

namespace FirmaDocs.IntegrationTests;

// ADR 0011: JSON allows the null character (U+0000) as "\u0000", but PostgreSQL stores it neither in text nor in jsonb.
// Every text that reaches the database answers 400 naming its field, before anything is saved, instead of failing when
// saved or queried. The API runs in Production, as in the compose.
public sealed class NulCharacterTests(PostgresFixture postgres) : IAsyncLifetime
{
    // As written in JSON: the C# string holds the escape, not the character. Bodies sent as objects use "\0" instead,
    // which the serializer writes as this escape.
    private const string Nul = @"\u0000";

    private readonly DemoKeys keys = DemoKeys.New();
    private readonly string storageRoot = Directory.CreateTempSubdirectory("firmadocs-nul-").FullName;
    private string connectionString = string.Empty;
    private WebApplicationFactory<Program>? factory;
    private HttpClient client = null!;
    private DocumentApi api = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        connectionString = postgres.NewConnectionString("api_nul");
        keys.MigrateAndSeed(connectionString);

        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseEnvironment(Environments.Production)
            .UseSetting("ConnectionStrings:Postgres", connectionString)
            .UseSetting("Storage:Root", storageRoot)
            .UseSetting("DemoMailbox:Enabled", "true"));
        client = factory.CreateClient();
        api = new DocumentApi(client);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        if (factory is not null)
        {
            await factory.DisposeAsync();
        }

        Directory.Delete(storageRoot, recursive: true);
    }

    [Fact]
    public async Task A_document_with_it_in_any_text_answers_400_naming_the_field_and_saves_nothing()
    {
        var cases = new (string Field, string Json)[]
        {
            ("title", DocumentJson(title: $"Contrato{Nul}")),
            ("description", DocumentJson().Replace("Contrato a plazo fijo", $"Contrato{Nul}", StringComparison.Ordinal)),
            ("documentType", DocumentJson().Replace("\"documentType\":\"Contrato\"", $"\"documentType\":\"Contrato{Nul}\"", StringComparison.Ordinal)),
            ("metadata", DocumentJson(metadata: $$"""{"area":"Ventas{{Nul}}"}""")),
            ("metadata", DocumentJson(metadata: $$$"""{"contract":{"ty{{{Nul}}}pe":"fijo"}}""")),
            ("signers[0].name", DocumentJson(signers: Signers(name: $"Ana{Nul}"))),
            ("signers[0].email", DocumentJson(signers: Signers(email: $"ana{Nul}@example.com"))),
            ("signers[0].role", DocumentJson(signers: Signers(role: $"Trabajadora{Nul}"))),
        };

        foreach (var (field, json) in cases)
        {
            await AssertNamesField(await api.Send(keys.ClientA, json), field);
        }

        // Rejected before the PDF is stored, so no file is left without its document.
        await using var db = TestDatabase.Open(connectionString, tenant: null);
        Assert.Equal(0, await TestDatabase.CountAsync(db, $"SELECT count(*)::int AS \"Value\" FROM documents"));
        Assert.Empty(Directory.EnumerateFiles(storageRoot, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Changing_a_document_or_rejecting_it_with_it_answers_400_naming_the_field()
    {
        var received = await Json(await api.Send(keys.ClientA, DocumentJson()));
        var id = received["id"]!.GetValue<Guid>();
        var signers = received["signers"]!.AsArray().Select(signer => signer!["id"]!.GetValue<Guid>()).ToArray();

        foreach (var field in new[] { "title", "description", "documentType" })
        {
            await AssertNamesField(await api.Patch($"/documents/{id}", keys.ClientA, $$"""{"{{field}}":"Contrato{{Nul}}"}"""), field);
        }

        await AssertNamesField(await api.Patch($"/documents/{id}", keys.ClientA, $$$"""{"metadata":{"area":"Ventas{{{Nul}}}"}}"""), "metadata");

        var replace = $"/documents/{id}/signers/{signers[1]}/replace";
        await AssertNamesField(await api.Post(replace, keys.ClientA, new { rut = "15.555.555-6", name = "Ana\0", email = "ana@example.com" }), "name");
        await AssertNamesField(await api.Post(replace, keys.ClientA, new { rut = "15.555.555-6", name = "Ana", email = "ana\0@example.com" }), "email");

        var token = (await Json(await api.Post($"/documents/{id}/signers/{signers[0]}/token", keys.ClientA)))["token"]!.GetValue<string>();
        var reject = new HttpRequestMessage(HttpMethod.Post, "/signer/reject") { Content = JsonContent.Create(new { reason = "No firmo\0" }) };
        reject.Headers.Add("X-Signer-Token", token);
        await AssertNamesField(await client.SendAsync(reject, Cancellation), "reason");

        var document = await Json(await api.Get($"/documents/{id}", keys.ClientA));
        Assert.Equal("Contrato laboral", document["title"]!.GetValue<string>());
        Assert.Equal("RECEIVED", document["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_template_with_it_answers_400_naming_the_field()
    {
        var cases = new (string Field, object Template)[]
        {
            ("name", Template(name: "Contrato\0")),
            ("roles[0].name", Template(role: "Trabajador\0")),
            ("roles[1].signer.name", Template(signerName: "Ana\0")),
            ("roles[1].signer.email", Template(signerEmail: "ana\0@empresa.cl")),
        };

        foreach (var (field, template) in cases)
        {
            await AssertNamesField(await api.Post("/templates", keys.ClientA, template), field);
        }
    }

    // ADR 0024: in a batch it rejects only its document, by its place, also in the part's name, which the errors repeat;
    // the partial answer is kept in jsonb for the idempotency key (ADR 0015), so a retry gets it again.
    [Fact]
    public async Task A_batch_with_it_rejects_only_that_document_naming_its_field()
    {
        var documents = $$"""[{{Document("c1")}},{{Document($"c{Nul}1")}},{{Document("c1", title: $"Finiquito{Nul}")}}]""";
        var pdfs = new Dictionary<string, byte[]> { ["c1"] = TestPdfs.Valid };
        var key = Guid.NewGuid().ToString();

        var response = await client.SendBatch(keys.ClientA, documents, pdfs, key);
        var retry = await client.SendBatch(keys.ClientA, documents, pdfs, key);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var batch = await Json(response);
        Assert.Equal(["documents[1].file", "documents[2].title"], batch["errors"]!.AsObject().Select(error => error.Key));
        Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);
        Assert.Equal(batch.ToJsonString(), (await Json(retry)).ToJsonString());
    }

    // A URL needs no rule of its own: Uri escapes it in the path, and in the host it is not a valid URL (ADR 0020).
    [Fact]
    public async Task A_notice_URL_keeps_it_escaped()
    {
        var response = await api.Put("/webhook", keys.ClientA, new { url = "https://example.com/avisos\0" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("https://example.com/avisos%00", (await Json(response))["url"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_query_with_it_answers_400_naming_the_parameter()
    {
        await AssertNamesField(await api.Get("/documents?signerEmail=ana%00@example.com", keys.ClientA), "signerEmail");
        await AssertNamesField(await client.GetAsync("/demo/mailbox?email=ana%00@example.com", Cancellation), "email");
    }

    private static string Signers(string name = "Ana", string email = "ana@example.com", string role = "Trabajadora") =>
        $$"""[{"rut":"11.111.111-1","name":"{{name}}","email":"{{email}}","position":1,"role":"{{role}}"}]""";

    private static object Template(
        string name = "Contrato laboral", string role = "Trabajador", string signerName = "Ana Soto", string signerEmail = "ana@empresa.cl") => new
        {
            name,
            signingOrder = "SEQUENTIAL",
            roles = new object[]
            {
                new { name = role },
                new { name = "Gerente", signer = new { rut = "12.345.678-5", name = signerName, email = signerEmail } },
            },
        };

    private static async Task AssertNamesField(HttpResponseMessage response, string field)
    {
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{field}: {(int)response.StatusCode}");
        var errors = (await Json(response))["errors"]!.AsObject();
        Assert.True(errors.ContainsKey(field), $"{field}: {errors.ToJsonString()}");
    }
}
