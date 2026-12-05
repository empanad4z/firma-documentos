using FirmaDocs.Api.Authentication;
using FirmaDocs.Api.Validation;
using FirmaDocs.Application.Documents;
using FluentValidation;
using Microsoft.Extensions.Options;
using JsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace FirmaDocs.Api.Documents;

/// <summary>
/// Routes of a client over its own documents, under /documents with the Client policy. The tenant filter hides other
/// clients' documents, so they answer 404 like a missing one (ADR 0008).
/// </summary>
public static class DocumentEndpoints
{
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    public static IServiceCollection AddDocumentEndpoints(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<ReceiveDocument>();
        services.AddScoped<IssueSignerToken>();
        services.AddScoped<DownloadDocument>();
        services.AddScoped<CancelDocument>();
        services.AddScoped<DeleteDocument>();
        services.AddScoped<UpdateDocument>();
        services.AddScoped<ReplaceSigner>();
        services.AddSingleton<IValidator<DocumentRequest>, DocumentRequestValidator>();
        services.AddSingleton<IValidator<DocumentListRequest>, DocumentListRequestValidator>();
        services.AddSingleton<IValidator<DocumentPatchRequest>, DocumentPatchRequestValidator>();
        services.AddSingleton<IValidator<ReplaceSignerRequest>, ReplaceSignerRequestValidator>();
        services.AddSingleton(new SignerTokenSettings(
            configuration.GetValue<TimeSpan?>("SignerTokens:Lifetime") ?? SignerTokenSettings.DefaultLifetime));
        return services;
    }

    public static IEndpointRouteBuilder MapDocumentEndpoints(this IEndpointRouteBuilder routes)
    {
        // The filter validates the JSON bodies of every route in the group (ADR 0011); the multipart POST calls its validator directly.
        var documents = routes.MapGroup("/documents")
            .RequireAuthorization(AuthorizationPolicies.Client)
            .WithRequestValidation();

        documents.MapPost("/", ReceiveAsync).WithName("ReceiveDocument");
        documents.MapGet("/", ListAsync).WithName("ListDocuments");
        documents.MapGet("/{id:guid}", GetAsync).WithName("GetDocument");
        documents.MapPatch("/{id:guid}", UpdateAsync).WithName("UpdateDocument");
        documents.MapDelete("/{id:guid}", DeleteAsync).WithName("DeleteDocument");
        documents.MapPost("/{id:guid}/cancel", CancelAsync).WithName("CancelDocument");
        documents.MapPost("/{documentId:guid}/signers/{signerId:guid}/replace", ReplaceSignerAsync).WithName("ReplaceSigner");
        documents.MapGet("/{id:guid}/original", DownloadOriginalAsync).WithName("DownloadOriginal");
        documents.MapGet("/{id:guid}/signed", DownloadSignedCopyAsync).WithName("DownloadSignedCopy");
        documents.MapPost("/{documentId:guid}/signers/{signerId:guid}/token", IssueSignerTokenAsync).WithName("IssueSignerToken");

        return routes;
    }

    /// <summary>
    /// POST /documents: multipart with the PDF ("file") and its data ("document"). Answers 202 right away with the
    /// document in RECEIVED; the worker prepares it later (requirement "1. Recepción de documentos").
    /// </summary>
    private static async Task<IResult> ReceiveAsync(
        HttpContext context,
        ReceiveDocument receiveDocument,
        IValidator<DocumentRequest> validator,
        IOptions<JsonOptions> jsonOptions,
        CancellationToken cancellationToken)
    {
        if (!TryReadIdempotencyKey(context.Request, out var idempotencyKey))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [IdempotencyKeyHeader] = ["The Idempotency-Key header must be a UUID, e.g. 3f2b8c9e-6a41-4d1f-9b7e-2c5a8e0d4f13."],
            });
        }

        var form = await ReceiveDocumentForm.ReadAsync(context, validator, jsonOptions.Value.SerializerOptions, cancellationToken);
        if (form.Errors is not null)
        {
            return TypedResults.ValidationProblem(form.Errors);
        }

        await using var pdf = form.File!.OpenReadStream();
        var result = await receiveDocument.ExecuteAsync(form.Command!, pdf, idempotencyKey, cancellationToken);
        if (result.IsIdempotencyKeyReused)
        {
            // The IETF draft answers 422: repeating the earlier answer would hide that this is another request (ADR 0015).
            return TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Idempotency key already used",
                detail: "This Idempotency-Key was used for a different request. Use a new key for a new document.");
        }

        var document = result.Document!;
        return TypedResults.Accepted($"/documents/{document.Id}", document);
    }

    /// <summary>
    /// GET /documents: the client's documents, newest first, with filters by state, creation date and signer, paged by
    /// cursor (ADR 0019). Deleted documents are not listed.
    /// </summary>
    private static async Task<IResult> ListAsync(
        [AsParameters] DocumentListRequest request, IDocumentQueries queries, CancellationToken cancellationToken) =>
        TypedResults.Ok(await queries.ListAsync(request.ToQuery(), cancellationToken));

    /// <summary>
    /// PATCH /documents/{id}: changes the document's data, as in JSON Merge Patch (RFC 7396) but with metadata replaced
    /// whole, while it is not finished (409 once it is). Answers the updated document.
    /// </summary>
    private static async Task<IResult> UpdateAsync(
        Guid id, DocumentPatchRequest request, UpdateDocument update, IDocumentQueries queries, CancellationToken cancellationToken) =>
        await update.ExecuteAsync(id, request.ToChanges(), cancellationToken)
            ? TypedResults.Ok(await queries.GetAsync(id, cancellationToken))
            : DocumentNotFound();

    /// <summary>
    /// DELETE /documents/{id}: a soft delete of a finished document (409 while it is in progress). After it, the document
    /// answers 404 to the client; support still sees it.
    /// </summary>
    private static async Task<IResult> DeleteAsync(Guid id, DeleteDocument delete, CancellationToken cancellationToken) =>
        await delete.ExecuteAsync(id, cancellationToken) ? TypedResults.NoContent() : DocumentNotFound();

    /// <summary>POST /documents/{id}/cancel: stops the flow (docs/estados.md). Answers the cancelled document.</summary>
    private static async Task<IResult> CancelAsync(
        Guid id, CancelDocument cancel, IDocumentQueries queries, CancellationToken cancellationToken) =>
        await cancel.ExecuteAsync(id, cancellationToken)
            ? TypedResults.Ok(await queries.GetAsync(id, cancellationToken))
            : DocumentNotFound();

    /// <summary>
    /// POST /documents/{documentId}/signers/{signerId}/replace: a new signer in the replaced one's position and state
    /// (docs/estados.md, note 2). Answers the new signer, who then needs a token (ADR 0016).
    /// </summary>
    private static async Task<IResult> ReplaceSignerAsync(
        Guid documentId,
        Guid signerId,
        ReplaceSignerRequest request,
        ReplaceSigner replace,
        CancellationToken cancellationToken) =>
        await replace.ExecuteAsync(documentId, signerId, request.ToNewSigner(), cancellationToken) is { } signer
            ? TypedResults.Ok(signer)
            : SignerNotFound();

    /// <summary>GET /documents/{id}: the document with its signers and history.</summary>
    private static async Task<IResult> GetAsync(Guid id, IDocumentQueries queries, CancellationToken cancellationToken) =>
        await queries.GetAsync(id, cancellationToken) is { } document ? TypedResults.Ok(document) : DocumentNotFound();

    /// <summary>GET /documents/{id}/original: the PDF as it was received, in any state (docs/estados.md, note 6).</summary>
    private static async Task<IResult> DownloadOriginalAsync(Guid id, DownloadDocument download, CancellationToken cancellationToken) =>
        await download.OriginalAsync(id, cancellationToken) is { } pdf
            ? TypedResults.File(pdf.Content, "application/pdf", pdf.FileName)
            : DocumentNotFound();

    /// <summary>GET /documents/{id}/signed: the signed copy, once the document is COMPLETED (409 before).</summary>
    private static async Task<IResult> DownloadSignedCopyAsync(Guid id, DownloadDocument download, CancellationToken cancellationToken) =>
        await download.SignedCopyAsync(id, cancellationToken) is { } pdf
            ? TypedResults.File(pdf.Content, "application/pdf", pdf.FileName)
            : DocumentNotFound();

    /// <summary>
    /// POST /documents/{documentId}/signers/{signerId}/token: a new token for the signer, which replaces the previous
    /// one (ADR 0016). 409 when the document or the signer cannot get one now.
    /// </summary>
    private static async Task<IResult> IssueSignerTokenAsync(
        Guid documentId,
        Guid signerId,
        IssueSignerToken issueSignerToken,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var token = await issueSignerToken.ExecuteAsync(documentId, signerId, cancellationToken);
        if (token is null)
        {
            return SignerNotFound();
        }

        // A secret: no cache may keep it.
        context.Response.Headers.CacheControl = "no-store";
        return TypedResults.Ok(token);
    }

    private static bool TryReadIdempotencyKey(HttpRequest request, out Guid? key)
    {
        key = null;
        if (!request.Headers.TryGetValue(IdempotencyKeyHeader, out var values))
        {
            return true;
        }

        if (values.Count == 1 && Guid.TryParseExact(values[0], "D", out var parsed))
        {
            key = parsed;
            return true;
        }

        return false;
    }

    private static IResult DocumentNotFound() =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Document not found");

    private static IResult SignerNotFound() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Signer not found",
            detail: "The document does not exist or the signer is not part of it.");
}
