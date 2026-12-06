using System.Net;
using FirmaDocs.IntegrationTests.Documents;
using Microsoft.AspNetCore.Mvc.Testing;
using static FirmaDocs.IntegrationTests.Documents.DocumentApi;

namespace FirmaDocs.IntegrationTests.Webhooks;

// ADR 0020: one notice URL per client, a "whsec_" secret kept while the URL changes and removed with it, and 400 for a
// URL that is not absolute http or https, or has a user or a fragment. ADR 0007: 401 and 403. ADR 0008: each client
// sees only its own.
public sealed class WebhookEndpointsTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly DemoKeys keys = DemoKeys.New();
    private WebApplicationFactory<Program>? factory;
    private HttpClient client = null!;
    private DocumentApi api = null!;

    public ValueTask InitializeAsync()
    {
        var connectionString = postgres.NewConnectionString("api_webhook");
        keys.MigrateAndSeed(connectionString);

        factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:Postgres", connectionString));
        client = factory.CreateClient();
        api = new DocumentApi(client);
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
    public async Task Without_a_key_is_unauthorized_and_with_a_support_key_is_forbidden()
    {
        var anonymous = await client.GetAsync("/webhook", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await api.Get("/webhook", keys.Support1)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Put("/webhook", keys.Support1, new { url = "https://erp.example.com/notices" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Delete("/webhook", keys.Support1)).StatusCode);
    }

    [Fact]
    public async Task A_client_without_a_url_gets_404()
    {
        var response = await api.Get("/webhook", keys.ClientA);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Registering_answers_the_url_and_a_whsec_secret_that_get_shows()
    {
        var registered = await api.Put("/webhook", keys.ClientA, new { url = "https://erp.example.com/notices?source=firmadocs" });

        Assert.Equal(HttpStatusCode.OK, registered.StatusCode);
        var body = await Json(registered);
        Assert.Equal("https://erp.example.com/notices?source=firmadocs", body["url"]!.GetValue<string>());
        var secret = body["secret"]!.GetValue<string>();
        Assert.StartsWith("whsec_", secret, StringComparison.Ordinal);
        Assert.Equal(32, Convert.FromBase64String(secret["whsec_".Length..]).Length);
        Assert.NotNull(body["updatedAt"]);

        var shown = await Json(await api.Get("/webhook", keys.ClientA));
        Assert.Equal(body.ToJsonString(), shown.ToJsonString());
    }

    [Fact]
    public async Task Changing_the_url_keeps_the_secret()
    {
        var first = await Json(await api.Put("/webhook", keys.ClientA, new { url = "https://erp.example.com/notices" }));

        var second = await Json(await api.Put("/webhook", keys.ClientA, new { url = "https://erp.example.com/v2/notices" }));

        Assert.Equal("https://erp.example.com/v2/notices", second["url"]!.GetValue<string>());
        Assert.Equal(first["secret"]!.GetValue<string>(), second["secret"]!.GetValue<string>());
    }

    [Fact]
    public async Task Deleting_stops_the_notices_and_the_next_url_gets_a_new_secret()
    {
        var first = await Json(await api.Put("/webhook", keys.ClientA, new { url = "https://erp.example.com/notices" }));

        Assert.Equal(HttpStatusCode.NoContent, (await api.Delete("/webhook", keys.ClientA)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Get("/webhook", keys.ClientA)).StatusCode);

        // Deleting again changes nothing.
        Assert.Equal(HttpStatusCode.NoContent, (await api.Delete("/webhook", keys.ClientA)).StatusCode);

        var again = await Json(await api.Put("/webhook", keys.ClientA, new { url = "https://erp.example.com/notices" }));
        Assert.NotEqual(first["secret"]!.GetValue<string>(), again["secret"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("/notices")]
    [InlineData("notices")]
    [InlineData("ftp://erp.example.com/notices")]
    [InlineData("https://user:password@erp.example.com/notices")]
    [InlineData("https://erp.example.com/notices#section")]
    [InlineData("")]
    [InlineData(null)]
    public async Task A_url_that_is_not_absolute_http_without_user_or_fragment_is_a_bad_request(string? url)
    {
        var response = await api.Put("/webhook", keys.ClientA, new { url });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull((await Json(response))["errors"]!["url"]);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Get("/webhook", keys.ClientA)).StatusCode);
    }

    [Fact]
    public async Task A_url_longer_than_2000_characters_is_a_bad_request()
    {
        var url = "https://erp.example.com/" + new string('a', 2000);

        var response = await api.Put("/webhook", keys.ClientA, new { url });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Each_client_sees_only_its_own_webhook()
    {
        var a = await Json(await api.Put("/webhook", keys.ClientA, new { url = "https://a.example.com/notices" }));

        Assert.Equal(HttpStatusCode.NotFound, (await api.Get("/webhook", keys.ClientB)).StatusCode);
        var b = await Json(await api.Put("/webhook", keys.ClientB, new { url = "https://b.example.com/notices" }));

        Assert.NotEqual(a["secret"]!.GetValue<string>(), b["secret"]!.GetValue<string>());
        Assert.Equal("https://a.example.com/notices", (await Json(await api.Get("/webhook", keys.ClientA)))["url"]!.GetValue<string>());

        // Removing B's leaves A's.
        await api.Delete("/webhook", keys.ClientB);
        Assert.Equal(HttpStatusCode.OK, (await api.Get("/webhook", keys.ClientA)).StatusCode);
    }
}
