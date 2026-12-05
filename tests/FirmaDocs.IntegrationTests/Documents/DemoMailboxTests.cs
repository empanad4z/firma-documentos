using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using static FirmaDocs.IntegrationTests.Documents.DocumentApi;

namespace FirmaDocs.IntegrationTests.Documents;

// ADR 0007 and ADR 0016: the mailbox stores and shows signer tokens in clear, so it is off unless DemoMailbox:Enabled
// says otherwise; only the demo compose turns it on.
public sealed class DemoMailboxTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly DemoKeys keys = DemoKeys.New();
    private string connectionString = string.Empty;
    private WebApplicationFactory<Program>? factory;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        connectionString = postgres.NewConnectionString("api_mailbox");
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
        var response = await client.SendAsync(request, Cancellation);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Without_the_setting_issuing_a_token_stores_no_token_in_clear()
    {
        using var client = factory!.CreateClient();
        var api = new DocumentApi(client);
        var received = await Json(await api.Send(keys.ClientA, DocumentJson()));

        var response = await api.Post($"/documents/{received["id"]}/signers/{received["signers"]![0]!["id"]}/token", keys.ClientA);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var db = TestDatabase.Open(connectionString, tenant: null);
        Assert.Equal(0, await db.MailboxMessages.CountAsync(Cancellation));
    }
}
