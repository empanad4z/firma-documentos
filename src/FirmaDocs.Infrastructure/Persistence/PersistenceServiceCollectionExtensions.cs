using FirmaDocs.Application.Clients;
using FirmaDocs.Infrastructure.Clients;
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
        services.AddScoped<IClientQueries, ClientQueries>();

        return services;
    }
}
