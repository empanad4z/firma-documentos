using System.Security.Cryptography;
using System.Text;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Application.Notices;
using FirmaDocs.Application.Webhooks;
using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Infrastructure.Persistence.Seeding;
using FirmaDocs.Infrastructure.Webhooks;
using FirmaDocs.IntegrationTests.Jobs;
using FirmaDocs.Notifier;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FirmaDocs.IntegrationTests.Notices;

/// <summary>
/// A new database with the demo clients, a <see cref="WebhookReceiver"/> and a clock that moves only when the test
/// says. Each <see cref="Notifier"/> is a replica with its own services over the same database and clock.
/// </summary>
internal sealed class NoticeScenario : IAsyncDisposable
{
    private readonly List<ServiceProvider> notifiers = [];
    private readonly string connectionString;

    private NoticeScenario(string connectionString, WebhookReceiver receiver)
    {
        this.connectionString = connectionString;
        Receiver = receiver;
    }

    public TestClock Clock { get; } = new();

    public WebhookReceiver Receiver { get; }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static async Task<NoticeScenario> StartAsync(PostgresFixture postgres)
    {
        var connectionString = postgres.NewConnectionString("notifier");
        DemoKeys.New().MigrateAndSeed(connectionString);
        return new NoticeScenario(connectionString, await WebhookReceiver.StartAsync());
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var notifier in notifiers)
        {
            await notifier.DisposeAsync();
        }

        await Receiver.DisposeAsync();
    }

    /// <summary>A notifier replica.</summary>
    /// <param name="sender">Replaces the 15-second time limit of each attempt.</param>
    /// <param name="decorate">Wraps its services with test doubles (<see cref="Races.Decorate"/>).</param>
    public NoticeRelay Notifier(
        NoticeRelaySettings? settings = null,
        WebhookSenderSettings? sender = null,
        bool allowPrivateNetworks = true,
        Action<IServiceCollection>? decorate = null)
    {
        var services = JobServices.Build(
            connectionString,
            configure: services =>
            {
                services.AddSingleton<TimeProvider>(Clock).AddNotifierServices(settings, allowPrivateNetworks);
                if (sender is not null)
                {
                    services.AddSingleton(sender);
                }
            },
            decorate: decorate);
        notifiers.Add(services);
        return services.GetRequiredService<NoticeRelay>();
    }

    /// <summary>One pass of the notifier, waiting for the sends it started.</summary>
    public static async Task<NoticePass> PassAsync(NoticeRelay notifier)
    {
        var pass = await notifier.StartDueAsync(Cancellation);
        await notifier.WhenIdleAsync();
        return pass;
    }

    /// <summary>Registers or changes the client's URL, as PUT /webhook does.</summary>
    /// <returns>The secret, new or kept.</returns>
    public async Task<string> SetWebhookAsync(Guid clientId, Uri url)
    {
        await using var db = TestDatabase.Open(connectionString, tenant: null);
        var client = await db.Clients.SingleAsync(client => client.Id == clientId, Cancellation);
        client.SetWebhook(url, WebhookSecret.New(), Clock.GetUtcNow());
        await db.SaveChangesAsync(Cancellation);
        return client.WebhookSecret!;
    }

    /// <summary>A document of the client and the due notice its preparation leaves, saved together.</summary>
    public async Task<OutboxMessage> NoticeAsync(Guid clientId)
    {
        var now = Clock.GetUtcNow();
        var document = Document.Receive(
            Guid.CreateVersion7(),
            new DocumentDetails("Contrato", null, null, null),
            SigningOrder.Parallel,
            expiresAt: null,
            [new NewSigner(Rut.Parse("12.345.678-5"), "Ana Pérez", Email.Parse("ana@example.com"))],
            new DocumentFile(Guid.CreateVersion7(), new string('a', DocumentFile.Sha256Length), 1024),
            new Actor(ActorType.Client, clientId),
            now);
        var notice = OutboxMessage.Notice(
            NoticeTypes.DocumentStatusChanged,
            clientId,
            document.Id,
            NoticePayload.StatusChanged(document.Id, 2, DocumentStatus.Received, DocumentStatus.InProgress, null, now),
            traceId: null,
            now);

        await using var db = TestDatabase.Open(connectionString, clientId);
        db.Documents.Add(document);
        db.OutboxMessages.Add(notice);
        await db.SaveChangesAsync(Cancellation);
        return notice;
    }

    public async Task<OutboxMessage> LoadAsync(Guid id)
    {
        await using var db = TestDatabase.Open(connectionString, tenant: null);
        return await db.OutboxMessages.AsNoTracking().SingleAsync(message => message.Id == id, Cancellation);
    }

    public async Task<List<OutboxMessage>> NoticesOfAsync(Guid clientId)
    {
        await using var db = TestDatabase.Open(connectionString, tenant: null);
        return await db.OutboxMessages.AsNoTracking()
            .Where(message => message.Kind == OutboxKind.Notice && message.ClientId == clientId)
            .ToListAsync(Cancellation);
    }

    /// <summary>
    /// Checks the webhook-signature header as a client would, with its own HMAC over the bytes that arrived
    /// (Standard Webhooks: "{id}.{timestamp}." followed by the body, keyed with the secret's decoded bytes).
    /// </summary>
    public static void AssertSigned(ReceivedNotice received, string secret)
    {
        var signed = Encoding.UTF8.GetBytes($"{received.Headers["webhook-id"]}.{received.Headers["webhook-timestamp"]}.")
            .Concat(received.Body)
            .ToArray();
        var key = Convert.FromBase64String(secret["whsec_".Length..]);
        Assert.Equal("v1," + Convert.ToBase64String(HMACSHA256.HashData(key, signed)), received.Headers["webhook-signature"]);
    }
}
