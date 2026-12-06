using System.Net;
using FirmaDocs.Application.Templates;
using FirmaDocs.IntegrationTests.Documents;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using static FirmaDocs.IntegrationTests.Documents.DocumentApi;

namespace FirmaDocs.IntegrationTests.Templates;

// ADR 0023: a client saves, reads, replaces and deletes its flow templates. ADR 0007: 401 and 403. ADR 0008: another
// client's template answers 404. ADR 0015: Idempotency-Key on POST /templates. ADR 0019: listed by cursor.
public sealed class TemplateEndpointsTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly DemoKeys keys = DemoKeys.New();
    private readonly Hook afterTemplateRead = new();
    private string connectionString = string.Empty;
    private WebApplicationFactory<Program>? factory;
    private HttpClient client = null!;
    private DocumentApi api = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>The example of the requirement: the worker changes, RR. HH. and the manager are always the same.</summary>
    public static object LaborContract(string name = "Contrato laboral") => new
    {
        name,
        signingOrder = "SEQUENTIAL",
        roles = new object[]
        {
            new { name = "Trabajador" },
            new { name = "RR. HH.", signer = new { rut = "12.345.678-5", name = "Ana Soto", email = "Ana.Soto@Empresa.cl" } },
            new { name = "Gerente", signer = new { rut = "10.000.013-K", name = "Luis Pérez", email = "luis@empresa.cl" } },
        },
    };

    public ValueTask InitializeAsync()
    {
        connectionString = postgres.NewConnectionString("api_template");
        keys.MigrateAndSeed(connectionString);

        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:Postgres", connectionString)
            .ConfigureTestServices(services => services
                .Decorate<ITemplateRepository>(inner => new PausingTemplateRepository(inner, afterTemplateRead))));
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
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/templates", Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Get("/templates", keys.Support1)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Post("/templates", keys.Support1, LaborContract())).StatusCode);
    }

    [Fact]
    public async Task Creating_answers_201_with_the_template_that_get_shows()
    {
        var response = await api.Post("/templates", keys.ClientA, LaborContract());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await Json(response);
        var id = created["id"]!.GetValue<Guid>();
        Assert.Equal($"/templates/{id}", response.Headers.Location!.OriginalString);
        Assert.Equal("Contrato laboral", created["name"]!.GetValue<string>());
        Assert.Equal("SEQUENTIAL", created["signingOrder"]!.GetValue<string>());
        Assert.Equal(["Trabajador", "RR. HH.", "Gerente"], created["roles"]!.AsArray().Select(role => role!["name"]!.GetValue<string>()));
        Assert.Null(created["roles"]![0]!["signer"]);

        // The fixed signer is kept normalized, as a document's signer: RUT without dots, email in lowercase.
        var fixedSigner = created["roles"]![1]!["signer"]!;
        Assert.Equal("12345678-5", fixedSigner["rut"]!.GetValue<string>());
        Assert.Equal("ana.soto@empresa.cl", fixedSigner["email"]!.GetValue<string>());

        var shown = await Json(await api.Get($"/templates/{id}", keys.ClientA));
        Assert.Equal(created.ToJsonString(), shown.ToJsonString());
    }

    [Fact]
    public async Task Replacing_changes_the_whole_template()
    {
        var id = await Create(keys.ClientA);

        var response = await api.Put($"/templates/{id}", keys.ClientA, new
        {
            name = "Anexo de contrato",
            signingOrder = "PARALLEL",
            roles = new object[] { new { name = "Trabajador" }, new { name = "Gerente" } },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var shown = await Json(await api.Get($"/templates/{id}", keys.ClientA));
        Assert.Equal("Anexo de contrato", shown["name"]!.GetValue<string>());
        Assert.Equal("PARALLEL", shown["signingOrder"]!.GetValue<string>());
        Assert.Equal(["Trabajador", "Gerente"], shown["roles"]!.AsArray().Select(role => role!["name"]!.GetValue<string>()));
        Assert.Null(shown["roles"]![1]!["signer"]);
    }

    [Fact]
    public async Task Of_two_replacements_at_the_same_time_the_last_one_wins_whole()
    {
        var id = await Create(keys.ClientA);
        var firstRead = new Checkpoint();
        afterTemplateRead.Pause = firstRead.PassAsync;

        // The first replacement changes only the name, and has read the template when the second one starts.
        var renaming = api.Put($"/templates/{id}", keys.ClientA, LaborContract("Contrato indefinido"));
        await firstRead.Reached;
        afterTemplateRead.Pause = null;

        // The second one changes only the roles, and saves first.
        var withOtherRoles = await api.Put($"/templates/{id}", keys.ClientA, new
        {
            name = "Contrato laboral",
            signingOrder = "SEQUENTIAL",
            roles = new object[] { new { name = "Trabajador" }, new { name = "Directora" } },
        });
        Assert.Equal(HttpStatusCode.OK, withOtherRoles.StatusCode);

        firstRead.Release();
        Assert.Equal(HttpStatusCode.OK, (await renaming).StatusCode);

        // The last one saved is whole: its name with its own roles, not the other request's.
        var shown = await Json(await api.Get($"/templates/{id}", keys.ClientA));
        Assert.Equal("Contrato indefinido", shown["name"]!.GetValue<string>());
        Assert.Equal(["Trabajador", "RR. HH.", "Gerente"], shown["roles"]!.AsArray().Select(role => role!["name"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Deleting_is_for_good()
    {
        var id = await Create(keys.ClientA);

        Assert.Equal(HttpStatusCode.NoContent, (await api.Delete($"/templates/{id}", keys.ClientA)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await api.Get($"/templates/{id}", keys.ClientA)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Put($"/templates/{id}", keys.ClientA, LaborContract())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Delete($"/templates/{id}", keys.ClientA)).StatusCode);
        await using var db = TestDatabase.Open(connectionString, tenant: null);
        Assert.Equal(0, await TestDatabase.CountAsync(db, $"SELECT count(*)::int AS \"Value\" FROM templates"));
    }

    [Fact]
    public async Task Another_clients_template_answers_404_and_is_not_listed()
    {
        var id = await Create(keys.ClientA);

        Assert.Equal(HttpStatusCode.NotFound, (await api.Get($"/templates/{id}", keys.ClientB)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Put($"/templates/{id}", keys.ClientB, LaborContract("Otro"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Delete($"/templates/{id}", keys.ClientB)).StatusCode);
        Assert.Empty((await Json(await api.Get("/templates", keys.ClientB)))["items"]!.AsArray());

        var unchanged = await Json(await api.Get($"/templates/{id}", keys.ClientA));
        Assert.Equal("Contrato laboral", unchanged["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task The_same_idempotency_key_and_content_answer_the_same_and_create_one_template()
    {
        var key = Guid.NewGuid().ToString();

        var first = await api.Post("/templates", keys.ClientA, LaborContract(), key);
        var second = await api.Post("/templates", keys.ClientA, LaborContract(), key);
        var otherContent = await api.Post("/templates", keys.ClientA, LaborContract("Otro nombre"), key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal(first.Headers.Location, second.Headers.Location);
        Assert.Equal((await Json(first)).ToJsonString(), (await Json(second)).ToJsonString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, otherContent.StatusCode);
        await using var db = TestDatabase.Open(connectionString, tenant: null);
        Assert.Equal(1, await TestDatabase.CountAsync(db, $"SELECT count(*)::int AS \"Value\" FROM templates"));
    }

    [Fact]
    public async Task An_idempotency_key_that_is_not_a_UUID_answers_400()
    {
        var response = await api.Post("/templates", keys.ClientA, LaborContract(), "retry-1");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await Json(response))["errors"]!.AsObject().ContainsKey("Idempotency-Key"));
    }

    [Fact]
    public async Task An_invalid_template_answers_400_naming_each_field_as_the_JSON()
    {
        var response = await api.Post("/templates", keys.ClientA, new
        {
            name = "",
            signingOrder = "IN_ORDER",
            roles = new object[]
            {
                new { name = "Gerente" },
                new { name = "gerente", signer = new { rut = "12.345.678-9", name = "Luis", email = "luis" } },
            },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await Json(response))["errors"]!.AsObject();
        Assert.Contains("name", errors.Select(error => error.Key));
        Assert.Contains("signingOrder", errors.Select(error => error.Key));
        Assert.Contains("roles", errors.Select(error => error.Key));
        Assert.Contains("roles[1].signer.rut", errors.Select(error => error.Key));
        Assert.Contains("roles[1].signer.email", errors.Select(error => error.Key));
    }

    [Fact]
    public async Task A_template_without_roles_answers_400()
    {
        var response = await api.Post("/templates", keys.ClientA, new { name = "Contrato", signingOrder = "SEQUENTIAL" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await Json(response))["errors"]!.AsObject().ContainsKey("roles"));
    }

    [Fact]
    public async Task A_role_that_is_not_an_object_answers_400()
    {
        var response = await api.Post("/templates", keys.ClientA, new { name = "Contrato", signingOrder = "SEQUENTIAL", roles = new object?[] { null } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await Json(response))["errors"]!.AsObject().ContainsKey("roles[0]"));
    }

    [Fact]
    public async Task The_listing_goes_newest_first_by_cursor_without_repeating_and_counts_on_request()
    {
        var ids = new List<Guid>();
        foreach (var name in new[] { "Primera", "Segunda", "Tercera" })
        {
            ids.Add(await Create(keys.ClientA, name));
        }

        var first = await Json(await api.Get("/templates?limit=2&includeTotal=true", keys.ClientA));
        var cursor = first["nextCursor"]!.GetValue<string>();
        var second = await Json(await api.Get($"/templates?limit=2&cursor={cursor}", keys.ClientA));

        var listed = first["items"]!.AsArray().Concat(second["items"]!.AsArray()).Select(item => item!["id"]!.GetValue<Guid>());
        Assert.Equal(Enumerable.Reverse(ids), listed);
        Assert.Equal(3, first["total"]!.GetValue<int>());
        Assert.Null(second["nextCursor"]);
        Assert.Null(second["total"]);
    }

    [Fact]
    public async Task A_cursor_that_is_not_one_answers_400()
    {
        var response = await api.Get("/templates?cursor=nope", keys.ClientA);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await Json(response))["errors"]!.AsObject().ContainsKey("cursor"));
    }

    private async Task<Guid> Create(string apiKey, string name = "Contrato laboral")
    {
        var response = await api.Post("/templates", apiKey, LaborContract(name));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Json(response))["id"]!.GetValue<Guid>();
    }
}
