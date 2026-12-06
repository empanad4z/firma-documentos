using FirmaDocs.Infrastructure.Persistence.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace FirmaDocs.Infrastructure.Persistence;

/// <summary>
/// Used only by the EF Core tools: to create migrations and inside the migrations bundle (ADR 0012).
/// The API, the worker, the dispatcher and the notifier never use it, so they never run seeding code.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<FirmaDocsDbContext>
{
    // Creating a migration does not connect to the database, so a placeholder is enough there.
    private const string PlaceholderConnectionString = "Host=localhost;Database=firmadocs";

    public FirmaDocsDbContext CreateDbContext(string[] args) =>
        Create(new ConfigurationBuilder().AddEnvironmentVariables().Build(), Console.Out);

    public static FirmaDocsDbContext Create(IConfiguration configuration, TextWriter? output = null)
    {
        var database = configuration.GetSection(DatabaseOptions.SectionName).Get<DatabaseOptions>();
        var connectionString = string.IsNullOrWhiteSpace(database?.Postgres) ? PlaceholderConnectionString : database.Postgres;

        var options = new DbContextOptionsBuilder<FirmaDocsDbContext>();
        FirmaDocsDbContext.Configure(options, connectionString);

        // The bundle runs the seed after the migrations, under the same migration lock (ADR 0012).
        var seed = configuration.GetSection(SeedOptions.SectionName).Get<SeedOptions>() ?? new SeedOptions();
        var seeder = new DemoDataSeeder(seed, TimeProvider.System, output);
        options
            .UseSeeding((context, _) => seeder.Seed(context))
            .UseAsyncSeeding((context, _, cancellationToken) => seeder.SeedAsync(context, cancellationToken));

        return new FirmaDocsDbContext(options.Options);
    }
}
