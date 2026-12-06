using FirmaDocs.Api.Authentication;
using FirmaDocs.Api.OpenApi;
using FirmaDocs.Api.Validation;
using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Listing;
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
            .WithRequestValidation()
            .WithTags("Documents");

        documents.MapPost("/", ReceiveAsync)
            .WithName("ReceiveDocument")
            .WithSummary("Send a document to sign")
            .WithDescription(
                "Answers 202 at once with the document in RECEIVED and its address in Location; the worker prepares it "
                + "later, and it turns IN_PROGRESS, or FAILED if the PDF cannot be read. Its signers then need a token.")
            .AcceptsDocumentForm()
            .Produces<ReceivedDocument>(StatusCodes.Status202Accepted)
            .ProducesValidationProblem()
            .WithIdempotencyKey();
        documents.MapGet("/", ListAsync)
            .WithName("ListDocuments")
            .WithSummary("List the client's documents")
            .WithDescription(
                "Newest first, with optional filters, one page at a time: pass nextCursor as cursor for the next one. "
                + "Deleted documents are not listed.")
            .Produces<Page<DocumentSummary>>()
            .ProducesValidationProblem();
        documents.MapGet("/{id:guid}", GetAsync)
            .WithName("GetDocument")
            .WithSummary("Get a document with its signers and history")
            .Produces<DocumentView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        documents.MapPatch("/{id:guid}", UpdateAsync)
            .WithName("UpdateDocument")
            .WithSummary("Update a document's data")
            .WithDescription(
                "Changes title, description, documentType or metadata while the document is not finished (409 once it "
                + "is). Signers, order, date and PDF cannot change: replace a signer, or cancel and send a new document.")
            .AcceptsDocumentPatch()
            .Produces<DocumentView>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        documents.MapDelete("/{id:guid}", DeleteAsync)
            .WithName("DeleteDocument")
            .WithSummary("Delete a finished document")
            .WithDescription("Only in a final state (409 otherwise). It then answers 404 to the client; support still sees it.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        documents.MapPost("/{id:guid}/cancel", CancelAsync)
            .WithName("CancelDocument")
            .WithSummary("Cancel a document")
            .WithDescription(
                "Stops the flow of a document that is not finished and answers it in CANCELLED; a signature in progress "
                + "turns INTERRUPTED. 409 once it is finished, or when every signer has already signed.")
            .Produces<DocumentView>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        documents.MapPost("/{documentId:guid}/signers/{signerId:guid}/replace", ReplaceSignerAsync)
            .WithName("ReplaceSigner")
            .WithSummary("Replace a signer who has not signed")
            .WithDescription(
                "The new signer takes the replaced one's position and state, and needs a token of its own. It can repeat "
                + "the replaced one's RUT, not another active signer's. 409 when the signer or the document cannot change.")
            .WithJsonExample("""{ "rut": "10.000.013-K", "name": "Luis Perez", "email": "luis@example.com" }""")
            .Produces<SignerView>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        documents.MapGet("/{id:guid}/original", DownloadOriginalAsync)
            .WithName("DownloadOriginal")
            .WithSummary("Download the PDF as it was received")
            .ProducesPdf()
            .ProducesProblem(StatusCodes.Status404NotFound);
        documents.MapGet("/{id:guid}/signed", DownloadSignedCopyAsync)
            .WithName("DownloadSignedCopy")
            .WithSummary("Download the signed copy")
            .WithDescription("The original's pages plus a signatures page, once the document is COMPLETED (409 before).")
            .ProducesPdf()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        documents.MapPost("/{documentId:guid}/signers/{signerId:guid}/token", IssueSignerTokenAsync)
            .WithName("IssueSignerToken")
            .WithSummary("Issue a signer's token")
            .WithDescription(
                "The token the signer sends in X-Signer-Token; it lasts a day and replaces the previous one. Only for a "
                + "signer in WAITING or PENDING of a document in RECEIVED or IN_PROGRESS, before its date (409 otherwise). "
                + "In the demo it also arrives at GET /demo/mailbox.")
            .Produces<IssuedSignerToken>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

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
        if (!IdempotencyKeyHeader.TryRead(context.Request, out var idempotencyKey))
        {
            return IdempotencyKeyHeader.NotAUuid();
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
            return IdempotencyKeyHeader.Reused("document");
        }

        // The signers do not fit the template, which only Application can tell, after reading it (ADR 0023).
        if (result.IsTemplateNotFound)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["templateId"] = [DocumentFlow.TemplateNotFoundMessage],
            });
        }

        if (result.TemplateErrors.Count > 0)
        {
            return TypedResults.ValidationProblem(result.TemplateErrors
                .GroupBy(error => error.SignerIndex is { } index ? $"signers[{index}].{error.Field}" : "signers")
                .ToDictionary(group => group.Key, group => group.Select(error => error.Message).ToArray()));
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

    private static IResult DocumentNotFound() =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Document not found");

    private static IResult SignerNotFound() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Signer not found",
            detail: "The document does not exist or the signer is not part of it.");
}
