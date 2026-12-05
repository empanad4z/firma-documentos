using FirmaDocs.Api.Authentication;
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
        services.AddSingleton<IValidator<DocumentRequest>, DocumentRequestValidator>();
        services.AddSingleton(new SignerTokenSettings(
            configuration.GetValue<TimeSpan?>("SignerTokens:Lifetime") ?? SignerTokenSettings.DefaultLifetime));
        return services;
    }

    public static IEndpointRouteBuilder MapDocumentEndpoints(this IEndpointRouteBuilder routes)
    {
        var documents = routes.MapGroup("/documents").RequireAuthorization(AuthorizationPolicies.Client);

        documents.MapPost("/", ReceiveAsync).WithName("ReceiveDocument");
        documents.MapGet("/{id:guid}", GetAsync).WithName("GetDocument");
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

    /// <summary>GET /documents/{id}: the document with its signers and history.</summary>
    private static async Task<IResult> GetAsync(Guid id, IDocumentQueries queries, CancellationToken cancellationToken) =>
        await queries.GetAsync(id, cancellationToken) is { } document ? TypedResults.Ok(document) : DocumentNotFound();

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
            return TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Signer not found",
                detail: "The document does not exist or the signer is not part of it.");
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
}
