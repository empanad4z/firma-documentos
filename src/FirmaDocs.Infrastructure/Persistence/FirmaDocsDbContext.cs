using FirmaDocs.Domain.Clients;
using FirmaDocs.Domain.Support;
using FirmaDocs.Infrastructure.Authentication;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Persistence;

public sealed class FirmaDocsDbContext(DbContextOptions<FirmaDocsDbContext> options) : DbContext(options)
{
    public DbSet<Client> Clients => Set<Client>();

    public DbSet<SupportAgent> SupportAgents => Set<SupportAgent>();

    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();

    /// <summary>
    /// Provider settings shared by the application processes and the design-time factory,
    /// so the migrations and the running code see the same model.
    /// </summary>
    public static DbContextOptionsBuilder Configure(DbContextOptionsBuilder options, string connectionString) =>
        options
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FirmaDocsDbContext).Assembly);
}
