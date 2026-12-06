using FirmaDocs.Application.Listing;
using FirmaDocs.Application.Support;
using FluentValidation;

namespace FirmaDocs.Api.Support;

/// <summary>
/// Support's routes over every client's documents, deleted ones included: the only routes that skip the tenant filter,
/// behind the group's Support policy (ADR 0008).
/// </summary>
public static class SupportDocumentEndpoints
{
    public static IServiceCollection AddSupportEndpoints(this IServiceCollection services) =>
        services
            .AddScoped<RetryDocument>()
            .AddSingleton<IValidator<SupportDocumentListRequest>, SupportDocumentListRequestValidator>();

    public static RouteGroupBuilder MapSupportDocumentEndpoints(this RouteGroupBuilder support)
    {
        support.MapGet("/documents", ListAsync)
            .WithName("SupportListDocuments")
            .WithSummary("List every client's documents")
            .WithDescription(
                "With the same filters and cursor as GET /documents, plus clientId; deleted documents included. Each one "
                + "shows its active signers, to see who is still missing.")
            .Produces<Page<SupportDocumentSummary>>()
            .ProducesValidationProblem();
        support.MapGet("/documents/{id:guid}", GetAsync)
            .WithName("SupportGetDocument")
            .WithSummary("Get any client's document")
            .WithDescription("The detail with its client and deletion mark.")
            .Produces<SupportDocumentView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        support.MapPost("/documents/{id:guid}/retry", RetryAsync)
            .WithName("SupportRetryDocument")
            .WithSummary("Retry a failed document")
            .WithDescription(
                "Only a FAILED document whose reason is the platform's (PROCESSING_ERROR or SIGNING_PROVIDER_UNAVAILABLE), "
                + "before its date; otherwise 409, with NOT_RETRYABLE for another reason and DOCUMENT_EXPIRED after the "
                + "date. Answers 202: the worker prepares or signs again later.")
            .Produces<SupportDocumentView>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return support;
    }

    /// <summary>
    /// GET /support/documents: every client's documents, or one client's with clientId, with the same filters and cursor
    /// as the client's listing (ADR 0019). Each one shows its active signers, to see who is still missing.
    /// </summary>
    private static async Task<IResult> ListAsync(
        [AsParameters] SupportDocumentListRequest request,
        ISupportDocumentQueries queries,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await queries.ListAsync(request.ToQuery(), request.ToClientId(), cancellationToken));

    /// <summary>GET /support/documents/{id}: the detail of any client's document, with its client and deletion mark.</summary>
    private static async Task<IResult> GetAsync(Guid id, ISupportDocumentQueries queries, CancellationToken cancellationToken) =>
        await queries.GetAsync(id, cancellationToken) is { } document ? TypedResults.Ok(document) : DocumentNotFound();

    /// <summary>
    /// POST /support/documents/{id}/retry: repeats what failed, if the cause is the platform's and before the date
    /// (docs/estados.md, note 4). Answers 202: the worker prepares or signs again later.
    /// </summary>
    private static async Task<IResult> RetryAsync(
        Guid id, RetryDocument retry, ISupportDocumentQueries queries, CancellationToken cancellationToken) =>
        await retry.ExecuteAsync(id, cancellationToken)
            ? TypedResults.Accepted($"/support/documents/{id}", await queries.GetAsync(id, cancellationToken))
            : DocumentNotFound();

    private static IResult DocumentNotFound() =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Document not found");
}
