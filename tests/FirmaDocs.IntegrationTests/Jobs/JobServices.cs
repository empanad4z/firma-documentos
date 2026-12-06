using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Application.Notices;
using FirmaDocs.Application.Signing;
using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Infrastructure.Pdf;
using FirmaDocs.Infrastructure.Persistence;
using FirmaDocs.Infrastructure.Persistence.Seeding;
using FirmaDocs.Infrastructure.Queue;
using FirmaDocs.Infrastructure.Signing;
using FirmaDocs.Infrastructure.Storage;
using FirmaDocs.Infrastructure.Tenancy;
using FirmaDocs.Infrastructure.Webhooks;
using FirmaDocs.Notifier;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FirmaDocs.IntegrationTests.Jobs;

/// <summary>The services the dispatcher and the worker register, over the test's PostgreSQL and, if given, Redis.</summary>
internal static class JobServices
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <param name="configure">Registers the process's services; it runs before the persistence, so a tenant or a clock wins.</param>
    /// <param name="decorate">Runs after every registration, to wrap a service with a test double (<see cref="Races.Decorate"/>).</param>
    public static ServiceProvider Build(
        string postgres,
        string? redis = null,
        string? storageRoot = null,
        Action<IServiceCollection>? configure = null,
        Action<IServiceCollection>? decorate = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = postgres,
                ["ConnectionStrings:Redis"] = redis,
                ["Storage:Root"] = storageRoot,

                // The simulated provider answers at once and never fails; a test that needs failures replaces it.
                ["SigningProvider:MinDelay"] = "00:00:00",
                ["SigningProvider:MaxDelay"] = "00:00:00",
                ["SigningProvider:FailureRate"] = "0",
            })
            .Build();

        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddLogging();
        configure?.Invoke(services);
        services.AddPersistence();
        if (redis is not null)
        {
            services.AddJobQueue();
        }

        decorate?.Invoke(services);
        return services.BuildServiceProvider();
    }

    /// <summary>What the worker's Program registers to process jobs. A test decorates or replaces services after it.</summary>
    public static IServiceCollection AddWorkerJobs(this IServiceCollection services) => services
        .AddJobTenant()
        .AddLocalFileStorage()
        .AddPdfInspector()
        .AddSignedCopyGenerator()
        .AddSimulatedSigningProvider()
        .AddSingleton(SigningSettings.Default)
        .AddScoped<PrepareDocument>()
        .AddScoped<ApplySignature>()
        .AddScoped<ProcessJob>();

    /// <summary>
    /// What the notifier's Program registers, with the relay as a singleton instead of a hosted service, so the test
    /// runs its passes.
    /// </summary>
    /// <param name="allowPrivateNetworks">
    /// True by default, because the in-process receiver is at 127.0.0.1; the tests of ADR 0022 turn it off.
    /// </param>
    public static IServiceCollection AddNotifierServices(
        this IServiceCollection services, NoticeRelaySettings? settings = null, bool allowPrivateNetworks = true)
    {
        services
            .AddWebhookSender()
            .AddScoped<ReserveDueNotices>()
            .AddScoped<DeliverNotice>()
            .AddSingleton(settings ?? NoticeRelaySettings.Default)
            .AddSingleton<NoticeRelay>();
        services.PostConfigure<WebhookOptions>(options => options.AllowPrivateNetworks = allowPrivateNetworks);
        return services;
    }

    /// <summary>
    /// Saves a PDF and a document of client A in RECEIVED, with its "document.prepare" job, as POST /documents does.
    /// Needs the storage registered.
    /// </summary>
    public static async Task<Guid> ReceiveDocumentAsync(this IServiceProvider services, string connectionString, byte[] pdf)
    {
        var documentId = Guid.CreateVersion7();
        var file = await services.GetRequiredService<IDocumentStorage>()
            .SaveAsync(DemoData.ClientAId, documentId, new MemoryStream(pdf), Cancellation);
        var document = Document.Receive(
            documentId,
            new DocumentDetails("Contrato", null, null, null),
            SigningOrder.Parallel,
            expiresAt: null,
            [new NewSigner(Rut.Parse("12.345.678-5"), "Ana Pérez", Email.Parse("ana@example.com"))],
            file,
            new Actor(ActorType.Client, DemoData.ClientAId),
            DateTimeOffset.UtcNow);

        await using var db = TestDatabase.Open(connectionString, DemoData.ClientAId);
        db.Documents.Add(document);
        await db.SaveChangesAsync(Cancellation);
        return documentId;
    }

    /// <summary>Runs a message as the worker does: in its own scope, with the message's client as the current one.</summary>
    public static async Task<JobOutcome> ProcessAsync(this IServiceProvider services, JobMessage message, bool giveUp = false)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.SetJobClient(message.ClientId);
        var processJob = scope.ServiceProvider.GetRequiredService<ProcessJob>();
        return giveUp ? await processJob.GiveUpAsync(message, Cancellation) : await processJob.ExecuteAsync(message, Cancellation);
    }

    /// <summary>The document's "document.prepare" job, as it is now in the outbox; its notices are left out.</summary>
    public static async Task<OutboxMessage> JobOfAsync(string connectionString, Guid documentId)
    {
        await using var db = TestDatabase.Open(connectionString, tenant: null);
        return await db.OutboxMessages.AsNoTracking()
            .SingleAsync(job => job.DocumentId == documentId && job.Kind == OutboxKind.Job, Cancellation);
    }
}
