using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Infrastructure.Persistence;
using FirmaDocs.Infrastructure.Persistence.Seeding;
using FirmaDocs.Infrastructure.Queue;
using FirmaDocs.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FirmaDocs.IntegrationTests.Jobs;

/// <summary>The services the dispatcher and the worker register, over the test's PostgreSQL and, if given, Redis.</summary>
internal static class JobServices
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static ServiceProvider Build(
        string postgres,
        string? redis = null,
        string? storageRoot = null,
        Action<IServiceCollection>? configure = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = postgres,
                ["ConnectionStrings:Redis"] = redis,
                ["Storage:Root"] = storageRoot,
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

        return services.BuildServiceProvider();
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

    /// <summary>The document's "document.prepare" job, as it is now in the outbox.</summary>
    public static async Task<OutboxMessage> JobOfAsync(string connectionString, Guid documentId)
    {
        await using var db = TestDatabase.Open(connectionString, tenant: null);
        return await db.OutboxMessages.AsNoTracking().SingleAsync(job => job.DocumentId == documentId, Cancellation);
    }
}
