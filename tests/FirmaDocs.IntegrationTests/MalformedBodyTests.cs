using System.Net;
using System.Text;
using FirmaDocs.IntegrationTests.Documents;
using Microsoft.Extensions.Hosting;
using static FirmaDocs.IntegrationTests.Documents.DocumentApi;
using static FirmaDocs.IntegrationTests.Documents.TestSystem;

namespace FirmaDocs.IntegrationTests;

// ADR 0011: a JSON body the API cannot read answers 400 naming "body", like any other malformed request. The API runs
// in Production, as in the compose: Development throws on such a body by default, which would hide a missing setting.
public sealed class MalformedBodyTests(PostgresFixture postgres) : IAsyncLifetime
{
    private TestSystem system = null!;

    public ValueTask InitializeAsync()
    {
        system = new TestSystem(postgres, "malformed", environment: Environments.Production);
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => system.DisposeAsync();

    [Fact]
    public async Task A_body_that_cannot_be_read_answers_400_naming_the_body()
    {
        var (id, signers) = await system.ReceiveAsync(system.Keys.ClientA);
        var token = await system.TokenAsync(id, signers[0]);
        var routes = new[]
        {
            (Path: $"/documents/{id}/signers/{signers[1]}/replace", Header: "X-Api-Key", Credential: system.Keys.ClientA, WrongType: """{"rut":5}"""),
            (Path: "/signer/reject", Header: "X-Signer-Token", Credential: token, WrongType: """{"reason":5}"""),
        };

        foreach (var route in routes)
        {
            // Not JSON, a field of the wrong type, null and nothing at all.
            foreach (var body in new[] { "not json", route.WrongType, "null", "" })
            {
                var response = await PostAsync(route.Path, route.Header, route.Credential, body, "application/json");

                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                var problem = await Json(response);
                Assert.Equal(["body"], problem["errors"]!.AsObject().Select(error => error.Key));
                Assert.NotNull(problem["traceId"]);
            }

            // Another media type is not a malformed body: 415, also as a problem.
            var text = await PostAsync(route.Path, route.Header, route.Credential, "No firmo.", "text/plain");
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, text.StatusCode);
            Assert.Equal("application/problem+json", text.Content.Headers.ContentType?.MediaType);
        }

        var document = await system.DocumentAsync(id);
        Assert.Equal("RECEIVED", Status(document));
        Assert.Equal(["WAITING", "WAITING"], SignerStatuses(document));
    }

    private Task<HttpResponseMessage> PostAsync(string path, string header, string credential, string body, string mediaType)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, mediaType) };
        request.Headers.Add(header, credential);
        return system.Client.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
