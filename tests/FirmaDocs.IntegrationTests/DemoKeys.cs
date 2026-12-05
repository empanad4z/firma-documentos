using System.Buffers.Text;
using System.Security.Cryptography;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace FirmaDocs.IntegrationTests;

/// <summary>Random demo keys in the "fdk_" format, so no test depends on the values of .env.example.</summary>
public sealed record DemoKeys(string ClientA, string ClientB, string Support1, string Support2)
{
    public static DemoKeys New() => new(NewKey(), NewKey(), NewKey(), NewKey());

    public static string NewKey() => "fdk_" + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public IEnumerable<string> All => [ClientA, ClientB, Support1, Support2];

    /// <summary>Runs the migrations and the seed through the design-time factory, the same path as the bundle (ADR 0012).</summary>
    public void MigrateAndSeed(string connectionString, bool seedEnabled = true)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = connectionString,
                ["Seed:Enabled"] = seedEnabled.ToString(),
                ["Seed:ApiKeys:ClientA"] = ClientA,
                ["Seed:ApiKeys:ClientB"] = ClientB,
                ["Seed:ApiKeys:Support1"] = Support1,
                ["Seed:ApiKeys:Support2"] = Support2,
            })
            .Build();

        using var context = DesignTimeDbContextFactory.Create(configuration);
        context.Database.Migrate();
    }
}
