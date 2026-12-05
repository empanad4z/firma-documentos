using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace FirmaDocs.Infrastructure.Persistence;

/// <summary>
/// Used only by the EF Core tools: to create migrations and inside the migrations bundle (ADR 0012).
/// The API, the worker and the dispatcher never use it.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<FirmaDocsDbContext>
{
    // Creating a migration does not connect to the database, so a placeholder is enough there.
    private const string PlaceholderConnectionString = "Host=localhost;Database=firmadocs";

    public FirmaDocsDbContext CreateDbContext(string[] args) =>
        Create(new ConfigurationBuilder().AddEnvironmentVariables().Build());

    public static FirmaDocsDbContext Create(IConfiguration configuration)
    {
        var database = configuration.GetSection(DatabaseOptions.SectionName).Get<DatabaseOptions>();
        var connectionString = string.IsNullOrWhiteSpace(database?.Postgres) ? PlaceholderConnectionString : database.Postgres;

        var options = new DbContextOptionsBuilder<FirmaDocsDbContext>();
        FirmaDocsDbContext.Configure(options, connectionString);

        return new FirmaDocsDbContext(options.Options);
    }
}
