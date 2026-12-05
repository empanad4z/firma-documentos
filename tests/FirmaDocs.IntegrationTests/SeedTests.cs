using FirmaDocs.Infrastructure.Authentication;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.IntegrationTests;

// ADR 0007 and ADR 0012: the initial load is idempotent, can be disabled and stores only hashes.
public sealed class SeedTests(PostgresFixture postgres)
{
    [Fact]
    public void Running_the_seed_twice_leaves_two_clients_and_two_support_agents()
    {
        var connectionString = postgres.NewConnectionString("seed_twice");
        var keys = DemoKeys.New();

        keys.MigrateAndSeed(connectionString);
        keys.MigrateAndSeed(connectionString);

        using var db = Open(connectionString);
        Assert.Equal(2, db.Clients.Count());
        Assert.Equal(2, db.SupportAgents.Count());
        Assert.Equal(4, db.ApiKeys.Count());
        Assert.Equal(4, db.ApiKeys.Count(key => key.RevokedAt == null));
    }

    [Fact]
    public void Disabled_seed_creates_nothing()
    {
        var connectionString = postgres.NewConnectionString("seed_disabled");

        DemoKeys.New().MigrateAndSeed(connectionString, seedEnabled: false);

        using var db = Open(connectionString);
        Assert.Empty(db.Clients);
        Assert.Empty(db.SupportAgents);
        Assert.Empty(db.ApiKeys);
    }

    [Fact]
    public void Changing_a_demo_key_adds_the_new_one_and_revokes_the_previous()
    {
        var connectionString = postgres.NewConnectionString("seed_rotation");
        var keys = DemoKeys.New();
        var rotated = keys with { ClientA = DemoKeys.NewKey() };

        keys.MigrateAndSeed(connectionString);
        rotated.MigrateAndSeed(connectionString);

        using var db = Open(connectionString);
        Assert.Equal(2, db.Clients.Count());
        Assert.NotNull(KeyFor(db, keys.ClientA).RevokedAt);
        Assert.Null(KeyFor(db, rotated.ClientA).RevokedAt);
        Assert.Equal(4, db.ApiKeys.Count(key => key.RevokedAt == null));
    }

    [Fact]
    public void Database_never_stores_a_key_in_plain_text()
    {
        var connectionString = postgres.NewConnectionString("seed_hashes");
        var keys = DemoKeys.New();

        keys.MigrateAndSeed(connectionString);

        using var db = Open(connectionString);
        foreach (var key in keys.All)
        {
            var rowsContainingKey = db.Database
                .SqlQuery<int>($"""
                    SELECT count(*)::int AS "Value" FROM (
                        SELECT k::text AS row FROM api_keys k
                        UNION ALL SELECT c::text FROM clients c
                        UNION ALL SELECT s::text FROM support_agents s) AS rows
                    WHERE strpos(row, {key}) > 0
                    """)
                .Single();
            Assert.Equal(0, rowsContainingKey);
        }
    }

    private static ApiKey KeyFor(FirmaDocsDbContext db, string key)
    {
        var hash = ApiKeyHasher.Hash(key);
        return db.ApiKeys.Single(apiKey => apiKey.KeyHash == hash);
    }

    private static FirmaDocsDbContext Open(string connectionString)
    {
        var options = new DbContextOptionsBuilder<FirmaDocsDbContext>();
        FirmaDocsDbContext.Configure(options, connectionString);
        return new FirmaDocsDbContext(options.Options);
    }
}
