using System.Net;
using System.Text.Json.Nodes;
using FirmaDocs.Application.Batches;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Application.Notices;
using FirmaDocs.Dispatcher;
using FirmaDocs.IntegrationTests.Batches;
using FirmaDocs.IntegrationTests.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FirmaDocs.IntegrationTests.Batches.BatchApi;
using static FirmaDocs.IntegrationTests.Documents.DocumentApi;

namespace FirmaDocs.IntegrationTests.Jobs;

// ADR 0025: the dispatcher records batch.finished once every document of a batch is settled, of every client, once
// per batch even when two passes run at the same time, and also when a retryable failure settles by its date.
public sealed class BatchFinishCheckTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly Dictionary<string, byte[]> OnePdf = new() { ["c1"] = TestPdfs.Valid };

    private readonly Hook afterBatchRead = new();
    private TestSystem system = null!;

    private BatchFinishCheck Check => system.Worker.GetRequiredService<BatchFinishCheck>();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        // The dispatcher's services for the check, next to the worker's.
        system = new TestSystem(
            postgres,
            "batch_finish",
            services => services
                .AddScoped<FinishBatch>()
                .AddSingleton(new BatchFinishSettings(BatchFinishSettings.DefaultInterval))
                .AddSingleton<BatchFinishCheck>(),
            decorateWorker: services => services.Decorate<IBatchRepository>(inner => new PausingBatchRepository(inner, afterBatchRead)));
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => system.DisposeAsync();

    [Fact]
    public async Task Records_one_notice_once_every_document_of_the_batch_is_settled_of_every_client()
    {
        var (batchA, documentsA) = await SendBatchAsync(system.Keys.ClientA, $"[{Document("c1")},{Document("c1", "Otro")}]");
        var (batchB, documentsB) = await SendBatchAsync(system.Keys.ClientB, $"[{Document("c1")}]");
        await CancelAsync(system.Keys.ClientA, documentsA[0]);

        Assert.Equal(new BatchFinishPass(Found: 0, Finished: 0), await Check.FinishDueAsync(Cancellation));

        // A document in a final state can be deleted while the batch is open: the notice counts it apart, as GET does.
        Assert.Equal(HttpStatusCode.NoContent, (await system.Api.Delete($"/documents/{documentsA[0]}", system.Keys.ClientA)).StatusCode);
        await CancelAsync(system.Keys.ClientA, documentsA[1]);
        await CancelAsync(system.Keys.ClientB, documentsB[0]);

        Assert.Equal(new BatchFinishPass(Found: 2, Finished: 2), await Check.FinishDueAsync(Cancellation));
        Assert.Equal(new BatchFinishPass(Found: 0, Finished: 0), await Check.FinishDueAsync(Cancellation));

        var notice = Assert.Single(await NoticesAsync(batchA));
        Assert.Equal(NoticeTypes.BatchFinished, notice.Type);
        Assert.Null(notice.DocumentId);
        var payload = JsonNode.Parse(notice.Payload!)!;
        Assert.Equal("batch.finished", payload["type"]!.GetValue<string>());
        Assert.Equal(batchA, payload["data"]!["batchId"]!.GetValue<Guid>());
        Assert.Equal(2, payload["data"]!["documentCount"]!.GetValue<int>());
        Assert.Equal(1, payload["data"]!["statusCounts"]!["CANCELLED"]!.GetValue<int>());
        Assert.Equal(1, payload["data"]!["deletedCount"]!.GetValue<int>());
        Assert.Equal(
            payload["data"]!["documentCount"]!.GetValue<int>(),
            payload["data"]!["statusCounts"]!.AsObject().Sum(count => count.Value!.GetValue<int>()) + payload["data"]!["deletedCount"]!.GetValue<int>());
        Assert.Single(await NoticesAsync(batchB));
    }

    [Fact]
    public async Task Two_passes_at_the_same_time_record_one_notice()
    {
        var (batchId, documents) = await SendBatchAsync(system.Keys.ClientA, $"[{Document("c1")}]");
        await CancelAsync(system.Keys.ClientA, documents[0]);

        // Both passes read the batch unfinished before either saves; only the first to save records the notice.
        var bothRead = new Rendezvous(2);
        afterBatchRead.Pause = bothRead.ArriveAsync;
        var passes = await Task.WhenAll(
            Task.Run(() => Check.FinishDueAsync(Cancellation), Cancellation),
            Task.Run(() => Check.FinishDueAsync(Cancellation), Cancellation));

        Assert.Equal(1, passes.Sum(pass => pass.Finished));
        Assert.Single(await NoticesAsync(batchId));
    }

    [Fact]
    public async Task A_retryable_failure_finishes_the_batch_when_its_date_passes()
    {
        var expiring = $$"""{"file":"c1","title":"Finiquito","signingOrder":"PARALLEL","expiresAt":"{{system.Clock.GetUtcNow().AddHours(1):O}}","signers":[{"rut":"11.111.111-1","name":"Juan","email":"juan@example.com"}]}""";
        var (batchId, documents) = await SendBatchAsync(system.Keys.ClientA, $"[{expiring}]");
        Assert.Equal(JobOutcome.GivenUp, await system.RunJobAsync(documents[0], giveUp: true));

        Assert.Equal(new BatchFinishPass(Found: 0, Finished: 0), await Check.FinishDueAsync(Cancellation));
        Assert.Equal("IN_PROGRESS", await BatchStatusAsync(batchId));

        system.Clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));

        Assert.Equal("FINISHED", await BatchStatusAsync(batchId));
        Assert.Equal(new BatchFinishPass(Found: 1, Finished: 1), await Check.FinishDueAsync(Cancellation));
        Assert.Single(await NoticesAsync(batchId));
    }

    private async Task<(Guid BatchId, Guid[] Documents)> SendBatchAsync(string apiKey, string documents)
    {
        var response = await system.Client.SendBatch(apiKey, documents, OnePdf);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var batch = await Json(response);
        return (batch["id"]!.GetValue<Guid>(), [.. batch["documents"]!.AsArray().Select(document => document!["id"]!.GetValue<Guid>())]);
    }

    private async Task CancelAsync(string apiKey, Guid documentId) =>
        Assert.Equal(HttpStatusCode.OK, (await system.Api.Post($"/documents/{documentId}/cancel", apiKey)).StatusCode);

    private async Task<string> BatchStatusAsync(Guid batchId) =>
        (await Json(await system.Api.Get($"/batches/{batchId}", system.Keys.ClientA)))["status"]!.GetValue<string>();

    private async Task<List<OutboxMessage>> NoticesAsync(Guid batchId)
    {
        await using var db = TestDatabase.Open(system.ConnectionString, tenant: null);
        return await db.OutboxMessages.AsNoTracking()
            .Where(message => message.Kind == OutboxKind.Notice && message.BatchId == batchId)
            .ToListAsync(Cancellation);
    }
}
