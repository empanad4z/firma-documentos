using System.Net;
using System.Text.Json.Nodes;
using FirmaDocs.Infrastructure.Persistence.Seeding;
using FirmaDocs.IntegrationTests.Documents;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using static FirmaDocs.IntegrationTests.Batches.BatchApi;
using static FirmaDocs.IntegrationTests.Documents.DocumentApi;
using static FirmaDocs.IntegrationTests.Templates.TemplateEndpointsTests;

namespace FirmaDocs.IntegrationTests.Batches;

// ADR 0024: the valid documents of a batch are received in one transaction and the invalid ones answered by their place;
// ADR 0025: the batch's progress is counted from its documents; ADR 0008: another client sees none of it; ADR 0015:
// the idempotency key covers the whole batch.
public sealed class BatchEndpointsTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly Dictionary<string, byte[]> OnePdf = new() { ["c1"] = TestPdfs.Valid };

    private readonly DemoKeys keys = DemoKeys.New();
    private readonly string storageRoot = Directory.CreateTempSubdirectory("firmadocs-batch-").FullName;
    private string connectionString = null!;
    private WebApplicationFactory<Program>? factory;
    private HttpClient client = null!;
    private DocumentApi api = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        connectionString = postgres.NewConnectionString("api_batch");
        keys.MigrateAndSeed(connectionString);

        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:Postgres", connectionString)
            .UseSetting("Storage:Root", storageRoot));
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
    public async Task The_valid_documents_are_received_and_the_invalid_ones_answered_by_their_place()
    {
        var templateId = await CreateTemplate();
        var documents = $$"""
            [
              {{Document("c1")}},
              {{Document("c1", rut: "11.111.111-2")}},
              {{Document("missing")}},
              {"file":"c2","title":"Contrato","templateId":"{{templateId}}","signers":[{"role":"Gerenta","rut":"11.111.111-1","name":"Juan","email":"juan@example.com"}]}
            ]
            """;

        var response = await client.SendBatch(keys.ClientA, documents, new Dictionary<string, byte[]> { ["c1"] = TestPdfs.Valid, ["c2"] = TestPdfs.Valid });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var batch = await Json(response);
        var batchId = batch["id"]!.GetValue<Guid>();
        Assert.Equal($"/batches/{batchId}", response.Headers.Location!.OriginalString);
        var received = Assert.Single(batch["documents"]!.AsArray())!;
        Assert.Equal(0, received["index"]!.GetValue<int>());
        Assert.Equal("RECEIVED", received["status"]!.GetValue<string>());
        Assert.Equal(
            // The template's errors as in a single document: the unknown role, and the "Trabajador" role left empty.
            ["documents[1].signers[0].rut", "documents[2].file", "documents[3].signers[0].role", "documents[3].signers"],
            batch["errors"]!.AsObject().Select(error => error.Key));

        await using var db = TestDatabase.Open(connectionString, DemoData.ClientAId);
        var document = Assert.Single(await db.Documents.ToListAsync(Cancellation));
        Assert.Equal(received["id"]!.GetValue<Guid>(), document.Id);
        Assert.Equal(batchId, document.BatchId);
        var stored = await db.Batches.SingleAsync(Cancellation);
        Assert.Equal((1, 3), (stored.DocumentCount, stored.InvalidCount));
        Assert.Single(await db.OutboxMessages
            .Where(message => message.Kind == Application.Jobs.OutboxKind.Job && message.DocumentId == document.Id)
            .ToListAsync(Cancellation));
    }

    [Fact]
    public async Task Two_documents_can_share_a_PDF_and_each_keeps_its_own_copy()
    {
        var response = await client.SendBatch(keys.ClientA, $"[{Document("c1", "Anexo Juan")},{Document("c1", "Anexo Ana", "12.345.678-5")}]", OnePdf);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var ids = (await Json(response))["documents"]!.AsArray().Select(document => document!["id"]!.GetValue<Guid>()).ToList();
        Assert.Equal(2, ids.Count);
        Assert.All(ids, id => Assert.Single(Directory.GetFiles(Path.Combine(storageRoot, DemoData.ClientAId.ToString(), id.ToString()))));
    }

    [Fact]
    public async Task A_batch_without_valid_documents_answers_400_and_saves_nothing()
    {
        var response = await client.SendBatch(
            keys.ClientA, $"[{Document("c1", rut: "1-1")},{Document("c9")}]", new Dictionary<string, byte[]> { ["c1"] = [.. "not a pdf"u8] });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await Json(response))["errors"]!.AsObject();
        Assert.Contains("documents[0].signers[0].rut", errors.Select(error => error.Key));
        Assert.Contains("documents[0].file", errors.Select(error => error.Key));
        Assert.Contains("documents[1].file", errors.Select(error => error.Key));
        await AssertNothingSaved();
    }

    public static TheoryData<string> InvalidRequests => ["no batch part", "no documents", "over 100 documents", "over 50 MB"];

    [Theory]
    [MemberData(nameof(InvalidRequests))]
    public async Task A_wrong_request_answers_400_and_saves_nothing(string kind)
    {
        var (documents, field) = kind switch
        {
            "no documents" => ("[]", "documents"),
            "over 100 documents" => ($"[{string.Join(',', Enumerable.Repeat(Document("c1"), 101))}]", "documents"),
            _ => ($"[{Document("c1")}]", "body"),
        };

        HttpResponseMessage response;
        if (kind == "no batch part")
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/batches")
            {
                Content = new MultipartFormDataContent { { new ByteArrayContent(TestPdfs.Valid), "c1", "c1.pdf" } },
            };
            request.Headers.Add("X-Api-Key", keys.ClientA);
            response = await client.SendAsync(request, Cancellation);
            field = "batch";
        }
        else
        {
            var pdfs = kind == "over 50 MB"
                ? new Dictionary<string, byte[]> { ["c1"] = TestPdfs.Valid, ["filler"] = new byte[50 * 1024 * 1024] }
                : OnePdf;
            response = await client.SendBatch(keys.ClientA, documents, pdfs);
        }

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull((await Json(response))["errors"]![field]);
        await AssertNothingSaved();
    }

    [Fact]
    public async Task The_same_idempotency_key_and_batch_answer_the_same_with_one_batch()
    {
        var key = Guid.NewGuid().ToString();
        var documents = $"[{Document("c1")},{Document("c1", rut: "1-1")}]";

        var first = await client.SendBatch(keys.ClientA, documents, OnePdf, key);
        var retry = await client.SendBatch(keys.ClientA, documents, OnePdf, key);

        Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);
        Assert.Equal(first.Headers.Location, retry.Headers.Location);
        Assert.Equal((await Json(first)).ToJsonString(), (await Json(retry)).ToJsonString());
        await using var db = TestDatabase.Open(connectionString, DemoData.ClientAId);
        Assert.Equal(1, await db.Batches.CountAsync(Cancellation));
        Assert.Equal(1, await db.Documents.CountAsync(Cancellation));
    }

    [Fact]
    public async Task The_same_idempotency_key_for_another_batch_or_operation_answers_422()
    {
        var key = Guid.NewGuid().ToString();
        await client.SendBatch(keys.ClientA, $"[{Document("c1")}]", OnePdf, key);
        var documentKey = Guid.NewGuid().ToString();
        await api.Send(keys.ClientA, DocumentJson(), idempotencyKey: documentKey);

        var otherBatch = await client.SendBatch(keys.ClientA, $"[{Document("c1", "Otro")}]", OnePdf, key);
        var otherOperation = await client.SendBatch(keys.ClientA, $"[{Document("c1")}]", OnePdf, documentKey);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, otherBatch.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, otherOperation.StatusCode);
    }

    [Fact]
    public async Task A_batch_answered_with_400_does_not_use_its_idempotency_key()
    {
        var key = Guid.NewGuid().ToString();

        var rejected = await client.SendBatch(keys.ClientA, $"[{Document("c1", rut: "1-1")}]", OnePdf, key);
        var fixedBatch = await client.SendBatch(keys.ClientA, $"[{Document("c1")}]", OnePdf, key);

        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, fixedBatch.StatusCode);
    }

    [Fact]
    public async Task The_batch_counts_its_documents_by_state_and_finishes_when_every_one_settles()
    {
        var batch = await Json(await client.SendBatch(keys.ClientA, $"[{Document("c1")},{Document("c1", "Otro")},{Document("c9")}]", OnePdf));
        var batchId = batch["id"]!.GetValue<Guid>();
        var ids = batch["documents"]!.AsArray().Select(document => document!["id"]!.GetValue<Guid>()).ToList();

        var received = await Json(await api.Get($"/batches/{batchId}", keys.ClientA));
        Assert.Equal("IN_PROGRESS", received["status"]!.GetValue<string>());

        // The answer to POST shows the time as PostgreSQL keeps it, to the microsecond, so both read the same.
        Assert.Equal(batch["createdAt"]!.GetValue<string>(), received["createdAt"]!.GetValue<string>());
        Assert.Equal((2, 1, 0), (received["documentCount"]!.GetValue<int>(), received["invalidCount"]!.GetValue<int>(), received["deletedCount"]!.GetValue<int>()));
        Assert.Equal(2, received["statusCounts"]!["RECEIVED"]!.GetValue<int>());
        Assert.Equal(7, received["statusCounts"]!.AsObject().Count);

        foreach (var id in ids)
        {
            Assert.Equal(HttpStatusCode.OK, (await api.Post($"/documents/{id}/cancel", keys.ClientA)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await api.Delete($"/documents/{ids[0]}", keys.ClientA)).StatusCode);
        var finished = await Json(await api.Get($"/batches/{batchId}", keys.ClientA));
        Assert.Equal("FINISHED", finished["status"]!.GetValue<string>());
        Assert.Equal(1, finished["statusCounts"]!["CANCELLED"]!.GetValue<int>());
        Assert.Equal(1, finished["deletedCount"]!.GetValue<int>());
    }

    [Fact]
    public async Task Another_client_does_not_see_the_batch_nor_its_documents()
    {
        var batchId = (await Json(await client.SendBatch(keys.ClientA, $"[{Document("c1")}]", OnePdf)))["id"]!.GetValue<Guid>();
        await api.Send(keys.ClientA, DocumentJson());

        Assert.Equal(HttpStatusCode.NotFound, (await api.Get($"/batches/{batchId}", keys.ClientB)).StatusCode);
        Assert.Empty((await Json(await api.Get("/batches", keys.ClientB)))["items"]!.AsArray());
        Assert.Empty((await Json(await api.Get($"/documents?batchId={batchId}", keys.ClientB)))["items"]!.AsArray());
        var own = await Json(await api.Get($"/documents?batchId={batchId}", keys.ClientA));
        Assert.Single(own["items"]!.AsArray());
        var detail = await Json(await api.Get($"/documents/{own["items"]![0]!["id"]}", keys.ClientA));
        Assert.Equal(batchId, detail["batchId"]!.GetValue<Guid>());
    }

    [Fact]
    public async Task The_batches_are_listed_newest_first_by_cursor()
    {
        var ids = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            ids.Add((await Json(await client.SendBatch(keys.ClientA, $"[{Document("c1")}]", OnePdf)))["id"]!.GetValue<Guid>());
        }

        var first = await Json(await api.Get("/batches?limit=2&includeTotal=true", keys.ClientA));
        var second = await Json(await api.Get($"/batches?limit=2&cursor={first["nextCursor"]}", keys.ClientA));

        Assert.Equal(3, first["total"]!.GetValue<int>());
        var listed = first["items"]!.AsArray().Concat(second["items"]!.AsArray()).Select(batch => batch!["id"]!.GetValue<Guid>());
        Assert.Equal(Enumerable.Reverse(ids), listed);
        Assert.Null(second["nextCursor"]);
        Assert.Equal("IN_PROGRESS", first["items"]![0]!["status"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.BadRequest, (await api.Get("/batches?limit=0", keys.ClientA)).StatusCode);
    }

    private async Task AssertNothingSaved()
    {
        await using var db = TestDatabase.Open(connectionString, tenant: null);
        Assert.Equal(0, await TestDatabase.CountAsync(db, $"SELECT count(*)::int AS \"Value\" FROM batches"));
        Assert.Equal(0, await TestDatabase.CountAsync(db, $"SELECT count(*)::int AS \"Value\" FROM documents"));
        Assert.Empty(Directory.EnumerateFiles(storageRoot, "*", SearchOption.AllDirectories));
    }

    private async Task<Guid> CreateTemplate()
    {
        var response = await api.Post("/templates", keys.ClientA, LaborContract());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Json(response))["id"]!.GetValue<Guid>();
    }
}
