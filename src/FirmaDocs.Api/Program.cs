using System.Text.Json;
using System.Text.Json.Serialization;
using FirmaDocs.Api.Authentication;
using FirmaDocs.Api.Batches;
using FirmaDocs.Api.Documents;
using FirmaDocs.Api.Errors;
using FirmaDocs.Api.Health;
using FirmaDocs.Api.Mailbox;
using FirmaDocs.Api.Me;
using FirmaDocs.Api.OpenApi;
using FirmaDocs.Api.Signing;
using FirmaDocs.Api.Support;
using FirmaDocs.Api.Templates;
using FirmaDocs.Api.Validation;
using FirmaDocs.Api.Webhooks;
using FirmaDocs.Infrastructure.Health;
using FirmaDocs.Infrastructure.Mailbox;
using FirmaDocs.Infrastructure.Persistence;
using FirmaDocs.Infrastructure.Storage;
using FirmaDocs.Infrastructure.Tenancy;
using FluentValidation;

var builder = WebApplication.CreateBuilder(args);

// The current client is the one behind the key or the signer token (ADR 0008); registered before the persistence's closed default.
builder.Services.AddActorTenant();
builder.Services.AddPersistence();
builder.Services.AddLocalFileStorage();
builder.Services.AddDemoMailbox();
builder.Services.AddActorAuthentication();
builder.Services.AddHealthChecks().AddDatabaseCheck();
builder.Services.AddDocumentEndpoints(builder.Configuration);
builder.Services.AddSignerEndpoints();
builder.Services.AddSupportEndpoints();
builder.Services.AddWebhookEndpoints();
builder.Services.AddTemplateEndpoints();
builder.Services.AddBatchEndpoints();
builder.Services.AddApiDocumentation();

// Errors answer with RFC 9457 problem details, which carry the request's traceId; 409 has a single handler (ADR 0010).
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ConflictExceptionHandler>();

// A body that cannot be bound throws in every environment, not only in Development, so that one handler answers it
// as a 400 naming the body; otherwise production would answer an empty 400 (ADR 0011).
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
builder.Services.AddExceptionHandler<BadRequestExceptionHandler>();

// Enums travel as in docs/estados.md: IN_PROGRESS, CLIENT, SUPPORT.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper)));

// Validation errors name the fields as the JSON does: signers[0].rut, not Signers[0].Rut.
ValidatorOptions.Global.PropertyNameResolver = (_, member, _) => member is null ? null : JsonNamingPolicy.CamelCase.ConvertName(member.Name);
ValidatorOptions.Global.DisplayNameResolver = (_, member, _) => member is null ? null : JsonNamingPolicy.CamelCase.ConvertName(member.Name);

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseApiDocumentationUi();
app.UseAuthentication();
app.UseActorLogScope();
app.UseAuthorization();

app.MapHealthEndpoints();
app.MapMeEndpoints();
app.MapDocumentEndpoints();
app.MapSignerEndpoints();
app.MapWebhookEndpoints();
app.MapTemplateEndpoints();
app.MapBatchEndpoints();
app.MapGroup("/support")
    .RequireAuthorization(AuthorizationPolicies.Support)
    .WithRequestValidation()
    .WithTags("Support")
    .MapClientEndpoints()
    .MapSupportDocumentEndpoints();
app.MapDemoMailbox();
app.MapApiDocumentation();

app.Run();
