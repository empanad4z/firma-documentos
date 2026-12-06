using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace FirmaDocs.IntegrationTests.Notices;

/// <summary>
/// A client's notice URL for the tests: a Kestrel server at 127.0.0.1 on a free port. It keeps each request as it came,
/// headers and body bytes, and answers each path as the test says: 200 by default, another status, a redirect, or
/// holding the answer at a <see cref="Hook"/>.
/// </summary>
internal sealed class WebhookReceiver : IAsyncDisposable
{
    private readonly WebApplication app;
    private readonly ConcurrentQueue<ReceivedNotice> received = new();
    private readonly ConcurrentDictionary<string, int> statuses = new();
    private readonly ConcurrentDictionary<string, Hook> holds = new();
    private readonly SemaphoreSlim arrivals = new(0);

    private WebhookReceiver(WebApplication app) => this.app = app;

    public IReadOnlyList<ReceivedNotice> Received => [.. received];

    public Uri BaseAddress { get; private set; } = null!;

    public static async Task<WebhookReceiver> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = "Testing",
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();

        var receiver = new WebhookReceiver(builder.Build());
        receiver.app.Run(receiver.HandleAsync);
        await receiver.app.StartAsync(TestContext.Current.CancellationToken);
        receiver.BaseAddress = new Uri(receiver.app.Urls.Single());
        return receiver;
    }

    public Uri Url(string path) => new(BaseAddress, path);

    /// <summary>Answers <paramref name="path"/> with this status; a 3xx redirects to another path, which records any visit.</summary>
    public void Respond(string path, int status) => statuses[path] = status;

    /// <summary>Holds the answer to <paramref name="path"/> at the hook, after recording the request.</summary>
    public void Hold(string path, Hook hook) => holds[path] = hook;

    public IReadOnlyList<ReceivedNotice> At(string path) => [.. received.Where(notice => notice.Path == path)];

    /// <summary>Waits until <paramref name="count"/> requests in all have arrived, with the races' time limit.</summary>
    public async Task WaitForAsync(int count)
    {
        using var timeout = new CancellationTokenSource(Races.Timeout);
        while (received.Count < count)
        {
            await arrivals.WaitAsync(timeout.Token);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await app.StopAsync();
        await app.DisposeAsync();
        arrivals.Dispose();
    }

    private async Task HandleAsync(HttpContext context)
    {
        using var body = new MemoryStream();
        await context.Request.Body.CopyToAsync(body, context.RequestAborted);
        var path = context.Request.Path.Value!;
        received.Enqueue(new ReceivedNotice(
            path,
            context.Request.Headers.ToDictionary(header => header.Key.ToLowerInvariant(), header => header.Value.ToString()),
            body.ToArray()));
        arrivals.Release();

        if (holds.TryGetValue(path, out var hook))
        {
            await hook.WaitAsync();
        }

        var status = statuses.GetValueOrDefault(path, StatusCodes.Status200OK);
        if (status is >= 300 and < 400)
        {
            context.Response.Headers.Location = Url("/redirected").ToString();
        }

        context.Response.StatusCode = status;
    }
}

/// <param name="Headers">By lowercase name.</param>
/// <param name="Body">The exact bytes that came, which the signature covers.</param>
internal sealed record ReceivedNotice(string Path, IReadOnlyDictionary<string, string> Headers, byte[] Body);
