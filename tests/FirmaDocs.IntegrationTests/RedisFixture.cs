using Testcontainers.Redis;

namespace FirmaDocs.IntegrationTests;

/// <summary>A real Redis, the same image as docker-compose.yml (ADR 0006), for the classes that use the job queue.</summary>
public sealed class RedisFixture : IAsyncLifetime
{
    private readonly RedisContainer container = new RedisBuilder("redis:8.6.8").Build();

    public string ConnectionString => container.GetConnectionString();

    public async ValueTask InitializeAsync() => await container.StartAsync();

    public async ValueTask DisposeAsync() => await container.DisposeAsync();
}
