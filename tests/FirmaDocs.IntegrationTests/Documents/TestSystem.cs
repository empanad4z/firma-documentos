using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using FirmaDocs.Application.Jobs;
using FirmaDocs.IntegrationTests.Jobs;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FirmaDocs.IntegrationTests.Documents.DocumentApi;

namespace FirmaDocs.IntegrationTests.Documents;

/// <summary>
/// The API and the worker's services over a new database and a temporary volume, with one clock the test moves. The
/// worker runs a job only when the test says, so each asynchronous step happens in a known order.
/// </summary>
internal sealed class TestSystem : IAsyncDisposable
{
    private readonly string storageRoot = Directory.CreateTempSubdirectory("firmadocs-system-").FullName;
    private readonly WebApplicationFactory<Program> factory;

    /// <param name="configureWorker">Adds to the worker's services, e.g. the dispatcher's expiration check.</param>
    /// <param name="environment">The API's environment: Development, unless a test needs the compose's, Production.</param>
    /// <param name="decorateWorker">Wraps the worker's services once registered, e.g. to pause one (Races.cs).</param>
    public TestSystem(
        PostgresFixture postgres,
        string database,
        Action<IServiceCollection>? configureWorker = null,
        string environment = "Development",
        Action<IServiceCollection>? decorateWorker = null)
    {
        ConnectionString = postgres.NewConnectionString(database);
        Keys.MigrateAndSeed(ConnectionString);

        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseEnvironment(environment)
            .UseSetting("ConnectionStrings:Postgres", ConnectionString)
            .UseSetting("Storage:Root", storageRoot)
            .ConfigureTestServices(services => services.AddSingleton<TimeProvider>(Clock)));
        Client = factory.CreateClient();
        Api = new DocumentApi(Client);

        // The simulated provider answers at once and never fails.
        Worker = JobServices.Build(ConnectionString, storageRoot: storageRoot, configure: services =>
        {
            services.AddSingleton<TimeProvider>(Clock).AddWorkerJobs();
            configureWorker?.Invoke(services);
        }, decorate: decorateWorker);
    }

    public DemoKeys Keys { get; } = DemoKeys.New();

    public TestClock Clock { get; } = new();

    public string ConnectionString { get; }

    public HttpClient Client { get; }

    public DocumentApi Api { get; }

    public ServiceProvider Worker { get; }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>Sends a document through the API.</summary>
    /// <returns>Its id and its signers' ids, in signing order.</returns>
    public async Task<(Guid Id, Guid[] Signers)> ReceiveAsync(string apiKey, string? documentJson = null, byte[]? pdf = null)
    {
        var response = await Api.Send(apiKey, documentJson ?? DocumentJson(), pdf);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var received = await Json(response);
        return (received["id"]!.GetValue<Guid>(), [.. received["signers"]!.AsArray().Select(signer => signer!["id"]!.GetValue<Guid>())]);
    }

    /// <summary>Sends a document through the API and lets the worker prepare it.</summary>
    public async Task<(Guid Id, Guid[] Signers)> PreparedAsync(string apiKey, string? documentJson = null)
    {
        var document = await ReceiveAsync(apiKey, documentJson);
        Assert.Equal(JobOutcome.Completed, await RunJobAsync(document.Id));
        return document;
    }

    /// <summary>
    /// Runs the document's job that is not completed yet, as the worker does with its queue message: its preparation,
    /// or the signature of the given signer.
    /// </summary>
    public async Task<JobOutcome> RunJobAsync(Guid documentId, Guid? signerId = null, bool giveUp = false)
    {
        await using var db = TestDatabase.Open(ConnectionString, tenant: null);
        var job = await db.OutboxMessages.AsNoTracking().SingleAsync(
            message => message.Kind == OutboxKind.Job
                && message.DocumentId == documentId
                && message.SignerId == signerId
                && message.Status != OutboxStatus.Completed,
            Cancellation);
        return await Worker.ProcessAsync(JobMessage.From(job), giveUp);
    }

    /// <summary>The jobs of a document's signer, oldest first.</summary>
    public async Task<List<OutboxMessage>> JobsAsync(Guid documentId, Guid? signerId = null)
    {
        await using var db = TestDatabase.Open(ConnectionString, tenant: null);
        return await db.OutboxMessages.AsNoTracking()
            .Where(message => message.Kind == OutboxKind.Job && message.DocumentId == documentId && message.SignerId == signerId)
            .OrderBy(message => message.CreatedAt)
            .ThenBy(message => message.Id)
            .ToListAsync(Cancellation);
    }

    public async Task<string> TokenAsync(Guid documentId, Guid signerId)
    {
        var response = await Api.Post($"/documents/{documentId}/signers/{signerId}/token", Keys.ClientA);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await Json(response))["token"]!.GetValue<string>();
    }

    public Task<HttpResponseMessage> AsSigner(HttpMethod method, string path, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-Signer-Token", token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return Client.SendAsync(request, Cancellation);
    }

    /// <summary>The document as its client sees it.</summary>
    public async Task<JsonNode> DocumentAsync(Guid id, string? apiKey = null)
    {
        var response = await Api.Get($"/documents/{id}", apiKey ?? Keys.ClientA);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Json(response);
    }

    public static string Status(JsonNode document) => document["status"]!.GetValue<string>();

    public static IEnumerable<string> SignerStatuses(JsonNode document) =>
        document["signers"]!.AsArray().Select(signer => signer!["status"]!.GetValue<string>());

    public static IEnumerable<string> HistoryEvents(JsonNode document) =>
        document["history"]!.AsArray().Select(entry => entry!["event"]!.GetValue<string>());

    public static async Task AssertConflict(Task<HttpResponseMessage> sending, string code)
    {
        var response = await sending;
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(code, (await Json(response))["code"]!.GetValue<string>());
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await factory.DisposeAsync();
        await Worker.DisposeAsync();
        Directory.Delete(storageRoot, recursive: true);
    }
}
