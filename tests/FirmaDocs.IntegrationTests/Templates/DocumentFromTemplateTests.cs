using System.Net;
using System.Text.Json.Nodes;
using FirmaDocs.IntegrationTests.Documents;
using Microsoft.AspNetCore.Mvc.Testing;
using static FirmaDocs.IntegrationTests.Documents.DocumentApi;
using static FirmaDocs.IntegrationTests.Templates.TemplateEndpointsTests;

namespace FirmaDocs.IntegrationTests.Templates;

// ADR 0023: a document sent with a template copies its order and roles, filled with the signers sent; replacing or
// deleting the template later does not change it. ADR 0008: another client's template cannot be used. ADR 0015: the
// idempotency fingerprint is the request's, not the template's.
public sealed class DocumentFromTemplateTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Worker = """{"role":"trabajador","rut":"11.111.111-1","name":"Juan Rojas","email":"juan@example.com"}""";

    private readonly DemoKeys keys = DemoKeys.New();
    private readonly string storageRoot = Directory.CreateTempSubdirectory("firmadocs-template-").FullName;
    private WebApplicationFactory<Program>? factory;
    private HttpClient client = null!;
    private DocumentApi api = null!;

    public ValueTask InitializeAsync()
    {
        var connectionString = postgres.NewConnectionString("api_from_template");
        keys.MigrateAndSeed(connectionString);

        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:Postgres", connectionString)
            .UseSetting("Storage:Root", storageRoot));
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

        Directory.Delete(storageRoot, recursive: true);
    }

    [Fact]
    public async Task The_document_follows_the_template_with_each_signer_in_its_role()
    {
        var templateId = await CreateTemplate();

        var response = await api.Send(keys.ClientA, WithTemplate(templateId, $"[{Worker}]"));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var received = await Json(response);
        Assert.Equal(["Trabajador", "RR. HH.", "Gerente"], Strings(received["signers"]!, "role"));
        Assert.Equal(["Juan Rojas", "Ana Soto", "Luis Pérez"], Strings(received["signers"]!, "name"));
        Assert.Equal([1, 2, 3], received["signers"]!.AsArray().Select(signer => signer!["position"]!.GetValue<int>()));

        var document = await Json(await api.Get($"/documents/{received["id"]}", keys.ClientA));
        Assert.Equal("SEQUENTIAL", document["signingOrder"]!.GetValue<string>());
        Assert.Equal(templateId, document["templateId"]!.GetValue<Guid>());
        Assert.Equal(["Trabajador", "RR. HH.", "Gerente"], Strings(document["signers"]!, "role"));
    }

    [Fact]
    public async Task Replacing_or_deleting_the_template_does_not_change_a_document_sent_with_it()
    {
        var templateId = await CreateTemplate();
        var id = (await Json(await api.Send(keys.ClientA, WithTemplate(templateId, $"[{Worker}]"))))["id"]!.GetValue<Guid>();
        var before = await Json(await api.Get($"/documents/{id}", keys.ClientA));

        await api.Put($"/templates/{templateId}", keys.ClientA, new
        {
            name = "Contrato laboral",
            signingOrder = "PARALLEL",
            roles = new object[] { new { name = "Trabajador" }, new { name = "Directora" } },
        });
        var afterReplace = await Json(await api.Get($"/documents/{id}", keys.ClientA));
        Assert.Equal(HttpStatusCode.NoContent, (await api.Delete($"/templates/{templateId}", keys.ClientA)).StatusCode);
        var afterDelete = await Json(await api.Get($"/documents/{id}", keys.ClientA));

        Assert.Equal(before.ToJsonString(), afterReplace.ToJsonString());
        Assert.Equal(before.ToJsonString(), afterDelete.ToJsonString());
    }

    [Fact]
    public async Task A_retry_with_the_same_idempotency_key_gets_the_same_answer_after_the_template_changed()
    {
        var templateId = await CreateTemplate();
        var key = Guid.NewGuid().ToString();
        var first = await api.Send(keys.ClientA, WithTemplate(templateId, $"[{Worker}]"), idempotencyKey: key);

        await api.Put($"/templates/{templateId}", keys.ClientA, new
        {
            name = "Contrato laboral",
            signingOrder = "SEQUENTIAL",
            roles = new object[] { new { name = "Trabajador" }, new { name = "Directora" } },
        });
        var retry = await api.Send(keys.ClientA, WithTemplate(templateId, $"[{Worker}]"), idempotencyKey: key);

        Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);
        Assert.Equal(first.Headers.Location, retry.Headers.Location);
        Assert.Equal((await Json(first)).ToJsonString(), (await Json(retry)).ToJsonString());
    }

    [Fact]
    public async Task Another_clients_template_answers_like_a_missing_one()
    {
        var templateId = await CreateTemplate();

        var otherClient = await api.Send(keys.ClientB, WithTemplate(templateId, $"[{Worker}]"));
        var missing = await api.Send(keys.ClientA, WithTemplate(Guid.NewGuid(), $"[{Worker}]"));

        Assert.Equal(HttpStatusCode.BadRequest, otherClient.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(
            (await Json(otherClient))["errors"]!.ToJsonString(),
            (await Json(missing))["errors"]!.ToJsonString());
        Assert.True((await Json(missing))["errors"]!.AsObject().ContainsKey("templateId"));
    }

    [Theory]
    [InlineData("""[{"role":"Supervisor","rut":"11.111.111-1","name":"Juan Rojas","email":"juan@example.com"}]""", "signers[0].role")]
    [InlineData("[]", "signers")]
    [InlineData("[null]", "signers[0]")]
    [InlineData("""[{"role":"Trabajador","rut":"10.000.013-K","name":"Luis Pérez","email":"luis@example.com"}]""", "signers[0].rut")]
    [InlineData("""[{"rut":"11.111.111-1","name":"Juan Rojas","email":"juan@example.com"}]""", "signers[0].role")]
    [InlineData("""[{"role":"Trabajador","rut":"11.111.111-1","name":"Juan Rojas","email":"juan@example.com","position":1}]""", "signers[0].position")]
    public async Task Signers_that_do_not_fill_the_template_answer_400_naming_the_field(string signers, string field)
    {
        var templateId = await CreateTemplate();

        var response = await api.Send(keys.ClientA, WithTemplate(templateId, signers));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await Json(response))["errors"]!.AsObject().ContainsKey(field), (await Json(response)).ToJsonString());
    }

    [Fact]
    public async Task The_signing_order_comes_from_the_template_and_is_not_sent()
    {
        var templateId = await CreateTemplate();

        var response = await api.Send(
            keys.ClientA,
            $$"""{"title":"Contrato","templateId":"{{templateId}}","signingOrder":"PARALLEL","signers":[{{Worker}}]}""");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await Json(response))["errors"]!.AsObject().ContainsKey("signingOrder"));
    }

    [Fact]
    public async Task A_replacement_keeps_the_role_and_without_a_template_the_role_is_an_optional_label()
    {
        var templateId = await CreateTemplate();
        var received = await Json(await api.Send(keys.ClientA, WithTemplate(templateId, $"[{Worker}]")));
        var documentId = received["id"]!.GetValue<Guid>();
        var manager = received["signers"]![2]!["id"]!.GetValue<Guid>();

        var replacement = await Json(await api.Post(
            $"/documents/{documentId}/signers/{manager}/replace",
            keys.ClientA,
            new { rut = "15.555.555-6", name = "Gerenta subrogante", email = "gerenta@example.com" }));

        Assert.Equal("Gerente", replacement["role"]!.GetValue<string>());

        var labeled = await Json(await api.Send(keys.ClientA, DocumentJson(signers:
            """[{"rut":"11.111.111-1","name":"Ana","email":"ana@example.com","position":1,"role":"Arrendataria"},{"rut":"12.345.678-5","name":"Luis","email":"luis@example.com","position":2}]""")));
        Assert.Equal("Arrendataria", labeled["signers"]![0]!["role"]!.GetValue<string>());
        Assert.Null(labeled["signers"]![1]!["role"]);
        Assert.Null((await Json(await api.Get($"/documents/{labeled["id"]}", keys.ClientA)))["templateId"]);
    }

    private static string WithTemplate(Guid templateId, string signers) =>
        $$"""{"title":"Contrato Juan Rojas","documentType":"Contrato","expiresAt":"2099-12-31T23:59:00-03:00","templateId":"{{templateId}}","signers":{{signers}}}""";

    private static List<string> Strings(JsonNode signers, string field) =>
        [.. signers.AsArray().Select(signer => signer![field]!.GetValue<string>())];

    private async Task<Guid> CreateTemplate()
    {
        var response = await api.Post("/templates", keys.ClientA, LaborContract());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Json(response))["id"]!.GetValue<Guid>();
    }
}
