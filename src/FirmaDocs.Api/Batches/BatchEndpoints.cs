using FirmaDocs.Api.Authentication;
using FirmaDocs.Api.Documents;
using FirmaDocs.Api.Validation;
using FirmaDocs.Application.Batches;
using FluentValidation;
using Microsoft.Extensions.Options;
using JsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace FirmaDocs.Api.Batches;

/// <summary>
/// Routes of a client over its batches, under /batches with the Client policy (ADR 0024, ADR 0025). The tenant filter
/// hides other clients' batches, so they answer 404 like a missing one (ADR 0008). A batch is not cancelled, updated or
/// deleted: its documents are, one by one.
/// </summary>
public static class BatchEndpoints
{
    public static IServiceCollection AddBatchEndpoints(this IServiceCollection services)
    {
        services.AddScoped<ReceiveBatch>();
        services.AddSingleton<IValidator<BatchListRequest>, BatchListRequestValidator>();
        return services;
    }

    public static IEndpointRouteBuilder MapBatchEndpoints(this IEndpointRouteBuilder routes)
    {
        // The filter validates the listing's query string (ADR 0011); the multipart POST calls the validator directly.
        var batches = routes.MapGroup("/batches")
            .RequireAuthorization(AuthorizationPolicies.Client)
            .WithRequestValidation();

        batches.MapPost("/", ReceiveAsync).WithName("ReceiveBatch");
        batches.MapGet("/", ListAsync).WithName("ListBatches");
        batches.MapGet("/{id:guid}", GetAsync).WithName("GetBatch");

        return routes;
    }

    /// <summary>
    /// POST /batches: multipart with a "batch" part ({"documents": […]}) and one part per PDF. Answers 202 right away with
    /// the documents created and the errors of the rest; 400 when none is valid (ADR 0024).
    /// </summary>
    private static async Task<IResult> ReceiveAsync(
        HttpContext context,
        ReceiveBatch receiveBatch,
        IValidator<DocumentRequest> validator,
        IOptions<JsonOptions> jsonOptions,
        CancellationToken cancellationToken)
    {
        if (!IdempotencyKeyHeader.TryRead(context.Request, out var idempotencyKey))
        {
            return IdempotencyKeyHeader.NotAUuid();
        }

        var form = await ReceiveBatchForm.ReadAsync(context, validator, jsonOptions.Value.SerializerOptions, cancellationToken);
        if (form.Errors is not null)
        {
            return TypedResults.ValidationProblem(form.Errors);
        }

        var result = await receiveBatch.ExecuteAsync(form.Items!, idempotencyKey, cancellationToken);
        if (result.IsIdempotencyKeyReused)
        {
            return IdempotencyKeyHeader.Reused("batch");
        }

        if (result.Batch is not { } batch)
        {
            return TypedResults.ValidationProblem(result.Errors);
        }

        return TypedResults.Accepted($"/batches/{batch.Id}", batch);
    }

    /// <summary>GET /batches: the client's batches with their progress, newest first, paged by cursor (ADR 0019).</summary>
    private static async Task<IResult> ListAsync(
        [AsParameters] BatchListRequest request, IBatchQueries queries, CancellationToken cancellationToken) =>
        TypedResults.Ok(await queries.ListAsync(request.ToQuery(), cancellationToken));

    /// <summary>
    /// GET /batches/{id}: the batch and how many of its documents are in each state (ADR 0025). Its documents are listed
    /// with GET /documents?batchId={id}.
    /// </summary>
    private static async Task<IResult> GetAsync(Guid id, IBatchQueries queries, CancellationToken cancellationToken) =>
        await queries.GetAsync(id, cancellationToken) is { } batch
            ? TypedResults.Ok(batch)
            : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Batch not found");
}
