using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace FirmaDocs.IntegrationTests.Documents;

// ADR 0007 and ADR 0016: the mailbox shows signer tokens in clear, so it is off unless DemoMailbox:Enabled says
// otherwise; only the demo compose turns it on.
public sealed class DemoMailboxTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly DemoKeys keys = DemoKeys.New();
    private WebApplicationFactory<Program>? factory;

    public ValueTask InitializeAsync()
    {
        var connectionString = postgres.NewConnectionString("api_mailbox");
        keys.MigrateAndSeed(connectionString);
        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:Postgres", connectionString)
            .UseSetting("Storage:Root", Path.GetTempPath()));
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (factory is not null)
        {
            await factory.DisposeAsync();
        }
    }

    [Fact]
    public async Task Without_the_setting_the_mailbox_does_not_exist()
    {
        using var client = factory!.CreateClient();

        // With a valid key, so the answer is about the route and not about authentication: an unknown route answers
        // 401 to an anonymous request, because the fallback policy requires authentication (ADR 0007).
        var request = new HttpRequestMessage(HttpMethod.Get, "/demo/mailbox?email=ana@example.com");
        request.Headers.Add("X-Api-Key", keys.ClientA);
        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
