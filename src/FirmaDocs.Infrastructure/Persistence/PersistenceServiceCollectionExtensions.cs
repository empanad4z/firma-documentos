using FirmaDocs.Application.Batches;
using FirmaDocs.Application.Clients;
using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Idempotency;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Application.Persistence;
using FirmaDocs.Application.Signing;
using FirmaDocs.Application.Support;
using FirmaDocs.Application.Templates;
using FirmaDocs.Application.Tenancy;
using FirmaDocs.Infrastructure.Batches;
using FirmaDocs.Infrastructure.Clients;
using FirmaDocs.Infrastructure.Documents;
using FirmaDocs.Infrastructure.Idempotency;
using FirmaDocs.Infrastructure.Jobs;
using FirmaDocs.Infrastructure.Support;
using FirmaDocs.Infrastructure.Templates;
using FirmaDocs.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace FirmaDocs.Infrastructure.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    /// <summary>Registers the DbContext. The connection string is read when the first context is created, so tests can replace it.</summary>
    public static IServiceCollection AddPersistence(this IServiceCollection services)
    {
        services.AddOptions<DatabaseOptions>()
            .BindConfiguration(DatabaseOptions.SectionName)
            .Validate(options => !string.IsNullOrWhiteSpace(options.Postgres), "ConnectionStrings:Postgres is required.")
            .ValidateOnStart();

        services.AddDbContext<FirmaDocsDbContext>((provider, options) =>
            FirmaDocsDbContext.Configure(options, provider.GetRequiredService<IOptions<DatabaseOptions>>().Value.Postgres));

        services.TryAddSingleton(TimeProvider.System);

        // Closed by default: each process that reads client data registers how it knows the current client.
        services.TryAddScoped<ICurrentTenant>(_ => NoTenant.Instance);

        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IClientRepository, ClientRepository>();
        services.AddScoped<IClientQueries, ClientQueries>();
        services.AddScoped<IDocumentRepository, DocumentRepository>();
        services.AddScoped<IDocumentQueries, DocumentQueries>();
        services.AddScoped<ISupportDocumentQueries, SupportDocumentQueries>();
        services.AddScoped<IExpiringDocuments, ExpiringDocuments>();
        services.AddScoped<ISignerQueries, SignerQueries>();
        services.AddScoped<ITemplateRepository, TemplateRepository>();
        services.AddScoped<ITemplateQueries, TemplateQueries>();
        services.AddScoped<IBatchRepository, BatchRepository>();
        services.AddScoped<IBatchQueries, BatchQueries>();
        services.AddScoped<IFinishedBatches, FinishedBatches>();
        services.AddScoped<IIdempotencyStore, IdempotencyStore>();
        services.AddScoped<IOutbox, Outbox>();

        return services;
    }
}
