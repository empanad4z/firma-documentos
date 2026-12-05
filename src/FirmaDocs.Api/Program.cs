using System.Text.Json;
using System.Text.Json.Serialization;
using FirmaDocs.Api.Authentication;
using FirmaDocs.Api.Health;
using FirmaDocs.Api.Me;
using FirmaDocs.Api.Support;
using FirmaDocs.Infrastructure.Health;
using FirmaDocs.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddPersistence();
builder.Services.AddApiKeyAuthentication();
builder.Services.AddHealthChecks().AddDatabaseCheck();

// Errors answer with RFC 9457 problem details, which carry the request's traceId.
builder.Services.AddProblemDetails();

// Enums travel as in docs/estados.md: IN_PROGRESS, CLIENT, SUPPORT.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper)));

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseActorLogScope();
app.UseAuthorization();

app.MapHealthEndpoints();
app.MapMeEndpoints();
app.MapGroup("/support")
    .RequireAuthorization(AuthorizationPolicies.Support)
    .MapClientEndpoints();

app.Run();
