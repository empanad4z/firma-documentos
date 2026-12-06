using FirmaDocs.Api.Authentication;
using FirmaDocs.Api.OpenApi;
using FirmaDocs.Api.Validation;
using FirmaDocs.Application.Listing;
using FirmaDocs.Application.Templates;
using FluentValidation;

namespace FirmaDocs.Api.Templates;

/// <summary>
/// Routes of a client over its flow templates, under /templates with the Client policy (ADR 0023). The tenant filter
/// hides other clients' templates, so they answer 404 like a missing one (ADR 0008).
/// </summary>
public static class TemplateEndpoints
{
    public static IServiceCollection AddTemplateEndpoints(this IServiceCollection services)
    {
        services.AddScoped<CreateTemplate>();
        services.AddScoped<ReplaceTemplate>();
        services.AddScoped<DeleteTemplate>();
        services.AddSingleton<IValidator<TemplateRequest>, TemplateRequestValidator>();
        services.AddSingleton<IValidator<TemplateListRequest>, TemplateListRequestValidator>();
        return services;
    }

    public static IEndpointRouteBuilder MapTemplateEndpoints(this IEndpointRouteBuilder routes)
    {
        var templates = routes.MapGroup("/templates")
            .RequireAuthorization(AuthorizationPolicies.Client)
            .WithRequestValidation()
            .WithTags("Templates");

        templates.MapPost("/", CreateAsync)
            .WithName("CreateTemplate")
            .WithSummary("Save a flow template")
            .WithDescription(
                "A name, the signing order and 1 to 10 roles in order, each with an optional fixed signer. A document sent "
                + "with its templateId takes the order and roles from it.")
            .Produces<TemplateView>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .WithIdempotencyKey()
            .WithJsonExample("""
                {
                  "name": "Contrato laboral",
                  "signingOrder": "SEQUENTIAL",
                  "roles": [
                    { "name": "Trabajador" },
                    { "name": "RR. HH.", "signer": { "rut": "12.345.678-5", "name": "Ana Soto", "email": "rrhh@example.com" } }
                  ]
                }
                """);
        templates.MapGet("/", ListAsync)
            .WithName("ListTemplates")
            .WithSummary("List the client's templates")
            .WithDescription("Newest first, one page at a time: pass nextCursor as cursor for the next one.")
            .Produces<Page<TemplateView>>()
            .ProducesValidationProblem();
        templates.MapGet("/{id:guid}", GetAsync)
            .WithName("GetTemplate")
            .WithSummary("Get a template")
            .Produces<TemplateView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        templates.MapPut("/{id:guid}", ReplaceAsync)
            .WithName("ReplaceTemplate")
            .WithSummary("Replace a template")
            .WithDescription("Replaces it whole. Documents already sent keep their own copy.")
            .WithJsonExample("""
                {
                  "name": "Contrato laboral",
                  "signingOrder": "PARALLEL",
                  "roles": [ { "name": "Trabajador" }, { "name": "Gerente" } ]
                }
                """)
            .Produces<TemplateView>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);
        templates.MapDelete("/{id:guid}", DeleteAsync)
            .WithName("DeleteTemplate")
            .WithSummary("Delete a template")
            .WithDescription("For good; documents sent with it are not affected.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return routes;
    }

    /// <summary>POST /templates: saves a template and answers 201 with it. Accepts an Idempotency-Key (ADR 0015).</summary>
    private static async Task<IResult> CreateAsync(
        TemplateRequest request, HttpContext context, CreateTemplate create, CancellationToken cancellationToken)
    {
        if (!IdempotencyKeyHeader.TryRead(context.Request, out var idempotencyKey))
        {
            return IdempotencyKeyHeader.NotAUuid();
        }

        var result = await create.ExecuteAsync(request.ToDefinition(), idempotencyKey, cancellationToken);
        if (result.IsIdempotencyKeyReused)
        {
            return IdempotencyKeyHeader.Reused("template");
        }

        var template = result.Template!;
        return TypedResults.Created($"/templates/{template.Id}", template);
    }

    /// <summary>GET /templates: the client's templates, newest first, paged by cursor (ADR 0019).</summary>
    private static async Task<IResult> ListAsync(
        [AsParameters] TemplateListRequest request, ITemplateQueries queries, CancellationToken cancellationToken) =>
        TypedResults.Ok(await queries.ListAsync(request.ToQuery(), cancellationToken));

    /// <summary>GET /templates/{id}: the template with its roles in signing order.</summary>
    private static async Task<IResult> GetAsync(Guid id, ITemplateQueries queries, CancellationToken cancellationToken) =>
        await queries.GetAsync(id, cancellationToken) is { } template ? TypedResults.Ok(template) : TemplateNotFound();

    /// <summary>PUT /templates/{id}: replaces the whole template. Documents already sent keep their copy (ADR 0023).</summary>
    private static async Task<IResult> ReplaceAsync(
        Guid id, TemplateRequest request, ReplaceTemplate replace, CancellationToken cancellationToken) =>
        await replace.ExecuteAsync(id, request.ToDefinition(), cancellationToken) is { } template
            ? TypedResults.Ok(template)
            : TemplateNotFound();

    /// <summary>DELETE /templates/{id}: deletes the template for good; documents sent with it are not affected.</summary>
    private static async Task<IResult> DeleteAsync(Guid id, DeleteTemplate delete, CancellationToken cancellationToken) =>
        await delete.ExecuteAsync(id, cancellationToken) ? TypedResults.NoContent() : TemplateNotFound();

    private static IResult TemplateNotFound() =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Template not found");
}
