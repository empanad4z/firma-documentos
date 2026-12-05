using System.Net;
using System.Net.Http.Json;
using FirmaDocs.Infrastructure.Persistence.Seeding;
using Microsoft.AspNetCore.Mvc.Testing;

namespace FirmaDocs.IntegrationTests;

// ADR 0007: no key, an unknown key or a revoked key answer 401; a valid key without the route's role answers 403.
public sealed class ApiKeyAuthenticationTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly DemoKeys keys = DemoKeys.New();
    private string connectionString = string.Empty;
    private WebApplicationFactory<Program>? factory;
    private HttpClient client = null!;

    public ValueTask InitializeAsync()
    {
        connectionString = postgres.NewConnectionString("auth");
        keys.MigrateAndSeed(connectionString);

        factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:Postgres", connectionString));
        client = factory.CreateClient();

        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        if (factory is not null)
        {
            await factory.DisposeAsync();
        }
    }

    [Fact]
    public async Task Request_without_a_key_is_unauthorized()
    {
        var response = await client.GetAsync("/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("ApiKey", Assert.Single(response.Headers.WwwAuthenticate).Scheme);
    }

    [Fact]
    public async Task Request_with_an_unknown_key_is_unauthorized()
    {
        var response = await Get("/me", DemoKeys.NewKey());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Request_with_a_revoked_key_is_unauthorized()
    {
        // Rotating the demo key in the seed revokes the previous one.
        var rotated = keys with { ClientA = DemoKeys.NewKey() };
        rotated.MigrateAndSeed(connectionString);

        var revoked = await Get("/me", keys.ClientA);
        var current = await Get("/me", rotated.ClientA);

        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
    }

    [Fact]
    public async Task Client_key_identifies_the_client()
    {
        var response = await Get("/me", keys.ClientA);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = await response.Content.ReadFromJsonAsync<MeBody>(TestContext.Current.CancellationToken);
        Assert.Equal(new MeBody("CLIENT", DemoData.ClientAId), me);
    }

    [Fact]
    public async Task Client_key_on_a_support_route_is_forbidden()
    {
        var response = await Get("/support/clients", keys.ClientB);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Support_key_lists_every_client()
    {
        var response = await Get("/support/clients", keys.Support1);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var clients = await response.Content.ReadFromJsonAsync<List<ClientBody>>(TestContext.Current.CancellationToken);
        Assert.Equal([DemoData.ClientAId, DemoData.ClientBId], clients!.Select(c => c.Id).Order());
    }

    [Fact]
    public async Task Health_endpoints_do_not_require_a_key()
    {
        var live = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);
        var ready = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }

    private Task<HttpResponseMessage> Get(string path, string apiKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("X-Api-Key", apiKey);
        return client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private sealed record MeBody(string ActorType, Guid ActorId);

    private sealed record ClientBody(Guid Id, string Name);
}
