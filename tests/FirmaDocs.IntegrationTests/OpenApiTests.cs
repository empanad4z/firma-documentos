using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;

namespace FirmaDocs.IntegrationTests;

// The OpenAPI document and Swagger UI exist only with OpenApi:Enabled, which Development and the demo compose turn on.
// They are public even though the fallback policy closes every other route (ADR 0007), and each operation asks for the
// credential its route group's policy takes.
public sealed class OpenApiTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string DocumentPath = "/openapi/v1.json";

    private readonly DemoKeys keys = DemoKeys.New();
    private string connectionString = string.Empty;
    private readonly List<WebApplicationFactory<Program>> factories = [];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        connectionString = postgres.NewConnectionString("api_openapi");
        keys.MigrateAndSeed(connectionString);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var factory in factories)
        {
            await factory.DisposeAsync();
        }
    }

    [Fact]
    public async Task With_the_setting_the_document_and_Swagger_UI_answer_without_a_key()
    {
        using var client = Api(enabled: true).CreateClient();

        var document = await client.GetAsync(DocumentPath, Cancellation);
        var ui = await client.GetAsync("/swagger/index.html", Cancellation);

        Assert.Equal(HttpStatusCode.OK, document.StatusCode);
        Assert.Equal("application/json", document.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.OK, ui.StatusCode);
        Assert.Equal("text/html", ui.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Without_the_setting_there_is_no_document_nor_Swagger_UI()
    {
        using var client = Api(enabled: false).CreateClient();

        foreach (var path in new[] { DocumentPath, "/swagger/index.html" })
        {
            // With a valid key, so the answer is about the route and not about authentication: an unknown route answers
            // 401 to an anonymous request, because of the fallback policy.
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("X-Api-Key", keys.ClientA);
            var response = await client.SendAsync(request, Cancellation);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Fact]
    public async Task Each_operation_takes_the_credential_of_its_route_group()
    {
        var document = await DocumentAsync();

        foreach (var (path, method, operation) in Operations(document))
        {
            var schemes = operation["security"]?.AsArray().SelectMany(requirement => requirement!.AsObject().Select(scheme => scheme.Key)).Order().ToList() ?? [];
            string[] expected = path switch
            {
                _ when path.StartsWith("/signer/", StringComparison.Ordinal) => ["SignerToken"],
                "/me" => ["ApiKey", "SignerToken"],
                _ when path.StartsWith("/demo/", StringComparison.Ordinal) => [],
                _ => ["ApiKey"],
            };

            Assert.True(expected.SequenceEqual(schemes), $"{method} {path} asks for [{string.Join(", ", schemes)}]");
        }

        var securitySchemes = document["components"]!["securitySchemes"]!;
        Assert.Equal("X-Api-Key", (string?)securitySchemes["ApiKey"]!["name"]);
        Assert.Equal("X-Signer-Token", (string?)securitySchemes["SignerToken"]!["name"]);
    }

    private WebApplicationFactory<Program> Api(bool enabled)
    {
        // Production, as in the compose, so that only the setting decides and not appsettings.Development.json.
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder
                .UseEnvironment(Environments.Production)
                .UseSetting("ConnectionStrings:Postgres", connectionString)
                .UseSetting("Storage:Root", Path.GetTempPath())
                .UseSetting("DemoMailbox:Enabled", "true");
            if (enabled)
            {
                builder.UseSetting("OpenApi:Enabled", "true");
            }
        });
        factories.Add(factory);
        return factory;
    }

    private async Task<JsonNode> DocumentAsync()
    {
        using var client = Api(enabled: true).CreateClient();
        var response = await client.GetAsync(DocumentPath, Cancellation);
        response.EnsureSuccessStatusCode();
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Cancellation))!;
    }

    private static IEnumerable<(string Path, string Method, JsonNode Operation)> Operations(JsonNode document) =>
        document["paths"]!.AsObject().SelectMany(path => path.Value!.AsObject()
            .Select(operation => (path.Key, operation.Key.ToUpperInvariant(), operation.Value!)));
}
