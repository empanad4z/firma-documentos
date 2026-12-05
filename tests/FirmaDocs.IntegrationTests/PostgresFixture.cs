using Npgsql;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(FirmaDocs.IntegrationTests.PostgresFixture))]

namespace FirmaDocs.IntegrationTests;

/// <summary>
/// One real PostgreSQL 18 for the whole test run, the same image as docker-compose.yml (ADR 0003).
/// Each test uses its own database, which EF Core creates when migrating.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    // Each test's database has its own connection pool, which keeps its idle connections after the test ends, so the
    // default limit of 100 runs out with every class running in parallel.
    private readonly PostgreSqlContainer container = new PostgreSqlBuilder("postgres:18")
        .WithCommand("-c", "max_connections=500")
        .Build();

    public string ConnectionString(string database) =>
        new NpgsqlConnectionStringBuilder(container.GetConnectionString()) { Database = database }.ConnectionString;

    public string NewConnectionString(string prefix) => ConnectionString($"{prefix}_{Guid.NewGuid():N}");

    public async ValueTask InitializeAsync() => await container.StartAsync();

    public async ValueTask DisposeAsync() => await container.DisposeAsync();
}
