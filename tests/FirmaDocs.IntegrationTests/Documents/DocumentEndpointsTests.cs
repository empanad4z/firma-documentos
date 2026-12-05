using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using FirmaDocs.Application.Documents;
using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Infrastructure.Persistence.Seeding;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.IntegrationTests.Documents;

// ADR 0008: another client's document answers 404. ADR 0011 and ADR 0014: a malformed request answers 400.
// ADR 0013: the PDF is stored under its client and document. ADR 0015: Idempotency-Key. ADR 0016: signer tokens.
public sealed class DocumentEndpointsTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly DemoKeys keys = DemoKeys.New();
    private readonly string storageRoot = Directory.CreateTempSubdirectory("firmadocs-api-").FullName;
    private string connectionString = string.Empty;
    private WebApplicationFactory<Program>? factory;
    private HttpClient client = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        connectionString = postgres.NewConnectionString("api_documents");
        keys.MigrateAndSeed(connectionString);

        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:Postgres", connectionString)
            .UseSetting("Storage:Root", storageRoot)
            .UseSetting("DemoMailbox:Enabled", "true"));
        client = factory.CreateClient();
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
    public async Task Receiving_answers_202_and_the_document_shows_its_signers_and_history()
    {
        var response = await Send(keys.ClientA, DocumentJson());

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var received = await Json(response);
        var id = received["id"]!.GetValue<Guid>();
        Assert.Equal($"/documents/{id}", response.Headers.Location!.OriginalString);
        Assert.Equal("RECEIVED", received["status"]!.GetValue<string>());
        Assert.Equal(["11111111-1", "12345678-5"], received["signers"]!.AsArray().Select(s => s!["rut"]!.GetValue<string>()));

        var document = await Json(await Get($"/documents/{id}", keys.ClientA));
        Assert.Equal("Contrato laboral", document["title"]!.GetValue<string>());
        Assert.Equal("SEQUENTIAL", document["signingOrder"]!.GetValue<string>());
        Assert.Equal("E-42", document["metadata"]!["employeeId"]!.GetValue<string>());
        var entry = Assert.Single(document["history"]!.AsArray());
        Assert.Equal("DOCUMENT_RECEIVED", entry!["event"]!.GetValue<string>());
        Assert.Equal("CLIENT", entry["actorType"]!.GetValue<string>());

        // The PDF is stored under its client and document, with the hash the database keeps (ADR 0013).
        var stored = Assert.Single(Directory.GetFiles(Path.Combine(storageRoot, DemoData.ClientAId.ToString(), id.ToString())));
        await using var db = TestDatabase.Open(connectionString, DemoData.ClientAId);
        var saved = await db.Documents.SingleAsync(d => d.Id == id, Cancellation);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(stored, Cancellation))), saved.OriginalFile.Sha256);
    }

    [Fact]
    public async Task Signers_in_order_are_stored_by_their_position()
    {
        var json = DocumentJson(signers: """[{"rut":"12.345.678-5","name":"Segunda","email":"b@example.com","position":2},{"rut":"11.111.111-1","name":"Primera","email":"a@example.com","position":1}]""");

        var received = await Json(await Send(keys.ClientA, json));

        Assert.Equal(["Primera", "Segunda"], received["signers"]!.AsArray().Select(s => s!["name"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Another_clients_document_is_not_found()
    {
        var received = await Json(await Send(keys.ClientA, DocumentJson()));
        var id = received["id"]!.GetValue<Guid>();
        var signerId = received["signers"]![0]!["id"]!.GetValue<Guid>();

        Assert.Equal(HttpStatusCode.NotFound, (await Get($"/documents/{id}", keys.ClientB)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post($"/documents/{id}/signers/{signerId}/token", keys.ClientB)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Get($"/documents/{Guid.NewGuid()}", keys.ClientA)).StatusCode);
    }

    [Fact]
    public async Task Support_keys_cannot_use_client_routes() =>
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(keys.Support1, DocumentJson())).StatusCode);

    public static TheoryData<string, string> InvalidDocuments => new()
    {
        { DocumentJson(signers: """[{"rut":"12.345.678-4","name":"Ana","email":"ana@example.com","position":1}]"""), "signers[0].rut" },
        { DocumentJson(signers: """[{"rut":"11.111.111-1","name":"Ana","email":"a@example.com","position":1},{"rut":"12.345.678-5","name":"Luis","email":"l@example.com","position":1}]"""), "signers" },
        { DocumentJson(signers: """[{"rut":"11.111.111-1","name":"Ana","email":"a@example.com"}]"""), "signers" },
        { DocumentJson(signers: """[{"rut":"11.111.111-1","name":"Ana","email":"a@example.com","position":1},{"rut":"11111111-1","name":"Ana","email":"a@example.com","position":2}]"""), "signers" },
        { DocumentJson(signers: """[{"rut":"11.111.111-1","name":"Ana","email":"no-email","position":1}]"""), "signers[0].email" },
        { DocumentJson(signers: "[]"), "signers" },
        { DocumentJson(title: ""), "title" },
        { DocumentJson(expiresAt: "2020-01-01T00:00:00Z"), "expiresAt" },
        { DocumentJson(expiresAt: "2099-01-01T00:00:00"), "expiresAt" },
        { DocumentJson(signingOrder: "RANDOM"), "signingOrder" },
        { DocumentJson(metadata: "\"text\""), "metadata" },
        { "{ not json", "document" },
    };

    [Theory]
    [MemberData(nameof(InvalidDocuments))]
    public async Task A_malformed_document_answers_400_naming_the_field(string json, string field)
    {
        var response = await Send(keys.ClientA, json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await Json(response))["errors"]!.AsObject().ContainsKey(field));
        await AssertNoDocuments();
    }

    public static TheoryData<string> InvalidFiles => ["empty", "not a PDF", "over 10 MB"];

    [Theory]
    [MemberData(nameof(InvalidFiles))]
    public async Task A_file_that_is_not_an_acceptable_PDF_answers_400(string kind)
    {
        byte[] file = kind switch
        {
            "empty" => [],
            "not a PDF" => "PK\u0003\u0004 a zip file"u8.ToArray(),
            _ => [.. "%PDF-1.7\n"u8, .. new byte[10 * 1024 * 1024]],
        };

        var response = await Send(keys.ClientA, DocumentJson(), file);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await Json(response))["errors"]!.AsObject().ContainsKey("file"));
        await AssertNoDocuments();
    }

    [Fact]
    public async Task The_same_idempotency_key_and_content_answer_the_same_and_create_one_document()
    {
        var key = Guid.NewGuid().ToString();

        var first = await Send(keys.ClientA, DocumentJson(), idempotencyKey: key);
        // Same data with other spacing and the expiration in another time zone (ADR 0015).
        var second = await Send(keys.ClientA, DocumentJson(spaced: true), idempotencyKey: key);

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);
        Assert.Equal(first.Headers.Location, second.Headers.Location);
        Assert.Equal((await Json(first)).ToJsonString(), (await Json(second)).ToJsonString());
        await using var db = TestDatabase.Open(connectionString, tenant: null);
        Assert.Equal(1, await TestDatabase.CountAsync(db, $"SELECT count(*)::int AS \"Value\" FROM documents"));
    }

    [Fact]
    public async Task The_same_idempotency_key_with_another_PDF_answers_422()
    {
        var key = Guid.NewGuid().ToString();
        await Send(keys.ClientA, DocumentJson(), idempotencyKey: key);

        var response = await Send(keys.ClientA, DocumentJson(), [.. TestPdfs.Valid, .. "\n% other"u8], idempotencyKey: key);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task A_rejected_request_does_not_use_its_idempotency_key_and_two_clients_can_share_one()
    {
        var key = Guid.NewGuid().ToString();

        var invalid = await Send(keys.ClientA, DocumentJson(title: ""), idempotencyKey: key);
        var corrected = await Send(keys.ClientA, DocumentJson(), idempotencyKey: key);
        var otherClient = await Send(keys.ClientB, DocumentJson(), idempotencyKey: key);

        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, corrected.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, otherClient.StatusCode);
        Assert.NotEqual(corrected.Headers.Location, otherClient.Headers.Location);
    }

    [Fact]
    public async Task An_idempotency_key_that_is_not_a_UUID_answers_400()
    {
        var response = await Send(keys.ClientA, DocumentJson(), idempotencyKey: "retry-1");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await Json(response))["errors"]!.AsObject().ContainsKey("Idempotency-Key"));
    }

    [Fact]
    public async Task Issuing_a_signer_token_stores_only_its_hash_and_writes_the_mailbox_and_the_history()
    {
        var received = await Json(await Send(keys.ClientA, DocumentJson()));
        var id = received["id"]!.GetValue<Guid>();
        var signerId = received["signers"]![0]!["id"]!.GetValue<Guid>();

        var response = await Post($"/documents/{id}/signers/{signerId}/token", keys.ClientA);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        var issued = await Json(response);
        var token = issued["token"]!.GetValue<string>();
        Assert.True(SignerToken.IsWellFormed(token));
        var expiresAt = issued["expiresAt"]!.GetValue<DateTimeOffset>();
        Assert.InRange(expiresAt - DateTimeOffset.UtcNow, TimeSpan.FromHours(23), TimeSpan.FromHours(25));

        await using (var db = TestDatabase.Open(connectionString, DemoData.ClientAId))
        {
            var signer = await db.Set<Signer>().SingleAsync(s => s.Id == signerId, Cancellation);
            Assert.Equal(SignerToken.Hash(token), signer.TokenHash);
            Assert.Equal(0, await TestDatabase.CountAsync(db, $"SELECT count(*)::int AS \"Value\" FROM signers s WHERE strpos(s::text, {token}) > 0"));
        }

        var mail = Assert.Single((await Json(await client.GetAsync("/demo/mailbox?email=TRABAJADOR@example.com", Cancellation))).AsArray());
        Assert.Equal(token, mail!["token"]!.GetValue<string>());
        Assert.Equal(signerId, mail["signerId"]!.GetValue<Guid>());

        var history = (await Json(await Get($"/documents/{id}", keys.ClientA)))["history"]!.AsArray();
        var issuedEntry = history.Single(e => e!["event"]!.GetValue<string>() == "SIGNER_TOKEN_ISSUED");
        Assert.Equal(signerId, issuedEntry!["signerId"]!.GetValue<Guid>());
        Assert.Equal("CLIENT", issuedEntry["actorType"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_new_signer_token_replaces_the_previous_one()
    {
        var received = await Json(await Send(keys.ClientA, DocumentJson()));
        var path = $"/documents/{received["id"]}/signers/{received["signers"]![0]!["id"]}/token";
        var signerId = received["signers"]![0]!["id"]!.GetValue<Guid>();

        var first = (await Json(await Post(path, keys.ClientA)))["token"]!.GetValue<string>();
        var second = (await Json(await Post(path, keys.ClientA)))["token"]!.GetValue<string>();

        Assert.NotEqual(first, second);
        await using var db = TestDatabase.Open(connectionString, DemoData.ClientAId);
        Assert.Equal(SignerToken.Hash(second), (await db.Set<Signer>().SingleAsync(s => s.Id == signerId, Cancellation)).TokenHash);
    }

    [Fact]
    public async Task A_failed_document_answers_409_to_a_signer_token()
    {
        var received = await Json(await Send(keys.ClientA, DocumentJson()));
        var id = received["id"]!.GetValue<Guid>();
        await using (var db = TestDatabase.Open(connectionString, DemoData.ClientAId))
        {
            var document = await db.Documents.Include(d => d.Signers).SingleAsync(d => d.Id == id, Cancellation);
            document.FailPreparation(FailureReason.PdfUnreadable, Actor.System, DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(Cancellation);
        }

        var response = await Post($"/documents/{id}/signers/{received["signers"]![0]!["id"]}/token", keys.ClientA);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(DocumentErrorCodes.InvalidState, (await Json(response))["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task An_unknown_signer_answers_404()
    {
        var received = await Json(await Send(keys.ClientA, DocumentJson()));

        var response = await Post($"/documents/{received["id"]}/signers/{Guid.NewGuid()}/token", keys.ClientA);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static string DocumentJson(
        string title = "Contrato laboral",
        string signingOrder = "SEQUENTIAL",
        string expiresAt = "2099-12-31T23:59:00-03:00",
        string metadata = """{"employeeId":"E-42","area":"Ventas"}""",
        string? signers = null,
        bool spaced = false)
    {
        signers ??= """[{"rut":"11.111.111-1","name":"Trabajador","email":"trabajador@example.com","position":1},{"rut":"12.345.678-5","name":"RR. HH.","email":"rrhh@example.com","position":2}]""";
        if (spaced)
        {
            // The same document: other spacing and field order, and the same moment in UTC.
            return $$"""
                {
                  "signers": {{signers}},
                  "metadata": { "employeeId": "E-42",  "area": "Ventas" },
                  "expiresAt": "2100-01-01T02:59:00Z",
                  "signingOrder": "{{signingOrder}}",
                  "documentType": "Contrato",
                  "description": "Contrato a plazo fijo",
                  "title": "{{title}}"
                }
                """;
        }

        return $$"""{"title":"{{title}}","description":"Contrato a plazo fijo","documentType":"Contrato","metadata":{{metadata}},"signingOrder":"{{signingOrder}}","expiresAt":"{{expiresAt}}","signers":{{signers}}}""";
    }

    private async Task<HttpResponseMessage> Send(string apiKey, string documentJson, byte[]? pdf = null, string? idempotencyKey = null)
    {
        var file = new ByteArrayContent(pdf ?? TestPdfs.Valid);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        var form = new MultipartFormDataContent
        {
            { file, "file", "contrato.pdf" },
            { new StringContent(documentJson), "document" },
        };

        var request = new HttpRequestMessage(HttpMethod.Post, "/documents") { Content = form };
        request.Headers.Add("X-Api-Key", apiKey);
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return await client.SendAsync(request, Cancellation);
    }

    private Task<HttpResponseMessage> Get(string path, string apiKey) => SendWithKey(HttpMethod.Get, path, apiKey);

    private Task<HttpResponseMessage> Post(string path, string apiKey) => SendWithKey(HttpMethod.Post, path, apiKey);

    private Task<HttpResponseMessage> SendWithKey(HttpMethod method, string path, string apiKey)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-Api-Key", apiKey);
        return client.SendAsync(request, Cancellation);
    }

    private static async Task<JsonNode> Json(HttpResponseMessage response) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync(Cancellation))
        ?? throw new InvalidOperationException("Empty response.");

    private async Task AssertNoDocuments()
    {
        await using var db = TestDatabase.Open(connectionString, tenant: null);
        Assert.Equal(0, await TestDatabase.CountAsync(db, $"SELECT count(*)::int AS \"Value\" FROM documents"));
        Assert.Empty(Directory.EnumerateFiles(storageRoot, "*", SearchOption.AllDirectories));
    }
}
