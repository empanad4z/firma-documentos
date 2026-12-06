using System.Diagnostics;
using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Idempotency;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Application.Mailbox;
using FirmaDocs.Application.Tenancy;
using FirmaDocs.Domain.Batches;
using FirmaDocs.Domain.Clients;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Support;
using FirmaDocs.Domain.Templates;
using FirmaDocs.Infrastructure.Authentication;
using FirmaDocs.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Persistence;

public sealed class FirmaDocsDbContext(DbContextOptions<FirmaDocsDbContext> options, ICurrentTenant tenant) : DbContext(options)
{
    /// <summary>Name of the query filter that isolates each client's data (ADR 0008).</summary>
    public const string TenantFilter = "Tenant";

    /// <summary>
    /// Name of the query filter that hides the documents a client deleted, apart from the tenant filter, so support can
    /// skip both and a process can skip only one (ADR 0008).
    /// </summary>
    public const string DeletedFilter = "Deleted";

    /// <summary>Without a current client, as the EF Core tools and the seed use it: client data is not visible.</summary>
    public FirmaDocsDbContext(DbContextOptions<FirmaDocsDbContext> options)
        : this(options, NoTenant.Instance)
    {
    }

    public DbSet<Client> Clients => Set<Client>();

    public DbSet<SupportAgent> SupportAgents => Set<SupportAgent>();

    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();

    public DbSet<Document> Documents => Set<Document>();

    public DbSet<DocumentHistoryEntry> DocumentHistory => Set<DocumentHistoryEntry>();

    public DbSet<FlowTemplate> Templates => Set<FlowTemplate>();

    public DbSet<Batch> Batches => Set<Batch>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<IdempotencyRecord> IdempotencyKeys => Set<IdempotencyRecord>();

    public DbSet<MailboxMessage> MailboxMessages => Set<MailboxMessage>();

    // Read on every query, so each context filters by its own client.
    private Guid? CurrentClientId => tenant.ClientId;

    /// <summary>
    /// Provider settings shared by the application processes and the design-time factory,
    /// so the migrations and the running code see the same model.
    /// </summary>
    public static DbContextOptionsBuilder Configure(DbContextOptionsBuilder options, string connectionString) =>
        options
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        RecordDocumentEvents();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        RecordDocumentEvents();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        // Enums are stored by name, so the database reads like the API and adding a value never renumbers the rest.
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(30);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FirmaDocsDbContext).Assembly);

        // Closed by default: without a current client nothing is returned, instead of everything (ADR 0008).
        modelBuilder.Entity<Document>().HasQueryFilter(
            TenantFilter, document => CurrentClientId != null && document.ClientId == CurrentClientId);
        modelBuilder.Entity<Document>().HasQueryFilter(DeletedFilter, document => document.DeletedAt == null);
        modelBuilder.Entity<Signer>().HasQueryFilter(
            TenantFilter, signer => CurrentClientId != null && signer.ClientId == CurrentClientId);
        modelBuilder.Entity<DocumentHistoryEntry>().HasQueryFilter(
            TenantFilter, entry => CurrentClientId != null && entry.ClientId == CurrentClientId);
        modelBuilder.Entity<FlowTemplate>().HasQueryFilter(
            TenantFilter, template => CurrentClientId != null && template.ClientId == CurrentClientId);
        modelBuilder.Entity<Batch>().HasQueryFilter(
            TenantFilter, batch => CurrentClientId != null && batch.ClientId == CurrentClientId);
    }

    /// <summary>
    /// Turns the events of every changed document into history and outbox rows right before saving, so they are
    /// committed in the same transaction as the change (ADR 0004, ADR 0010).
    /// </summary>
    private void RecordDocumentEvents()
    {
        var traceId = Activity.Current?.TraceId.ToString();
        var changed = ChangeTracker.Entries<Document>()
            .Select(entry => entry.Entity)
            .Where(document => document.Events.Count > 0)
            .ToList();

        foreach (var document in changed)
        {
            foreach (var change in document.Events)
            {
                var translated = DocumentEventTranslator.Translate(change, traceId);
                DocumentHistory.Add(translated.History);
                OutboxMessages.AddRange(translated.Messages);
            }

            document.ClearEvents();
        }
    }
}
