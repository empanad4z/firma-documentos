using FirmaDocs.Api.Authentication;
using FirmaDocs.Api.Validation;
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
            .WithRequestValidation();

        templates.MapPost("/", CreateAsync).WithName("CreateTemplate");
        templates.MapGet("/", ListAsync).WithName("ListTemplates");
        templates.MapGet("/{id:guid}", GetAsync).WithName("GetTemplate");
        templates.MapPut("/{id:guid}", ReplaceAsync).WithName("ReplaceTemplate");
        templates.MapDelete("/{id:guid}", DeleteAsync).WithName("DeleteTemplate");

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
