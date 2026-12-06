using FirmaDocs.Api.Authentication;
using FirmaDocs.Api.OpenApi;
using FirmaDocs.Api.Validation;
using FirmaDocs.Application.Actors;
using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Signing;
using FluentValidation;

namespace FirmaDocs.Api.Signing;

/// <summary>
/// Routes of a signer, under /signer with the Signer policy and the X-Signer-Token header (ADR 0007). They carry no ids:
/// the token says which signer and document, so a signer can never name another one.
/// </summary>
public static class SignerEndpoints
{
    public static IServiceCollection AddSignerEndpoints(this IServiceCollection services)
    {
        services.AddScoped<SignDocument>();
        services.AddScoped<RejectDocument>();
        services.AddScoped<DownloadDocumentToSign>();
        services.AddSingleton<IValidator<RejectRequest>, RejectRequestValidator>();
        return services;
    }

    public static IEndpointRouteBuilder MapSignerEndpoints(this IEndpointRouteBuilder routes)
    {
        var signer = routes.MapGroup("/signer")
            .RequireAuthorization(AuthorizationPolicies.Signer)
            .WithRequestValidation()
            .WithTags("Signer");

        signer.MapGet("/document", GetDocumentAsync)
            .WithName("GetSignerDocument")
            .WithSummary("Get the document to sign")
            .WithDescription("The document and only this signer's own data: the token says which signer and document.")
            .Produces<SignerDocumentView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        signer.MapGet("/document/pdf", DownloadAsync)
            .WithName("DownloadDocumentToSign")
            .WithSummary("Download the PDF to sign")
            .WithDescription("The original, while the signer can still sign it (409 otherwise).")
            .ProducesPdf()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        signer.MapPost("/sign", SignAsync)
            .WithName("SignDocument")
            .WithSummary("Sign the document")
            .WithDescription(
                "Answers 202 with the signer in SIGNING; the worker applies the signature later and the signer turns "
                + "SIGNED. 409 when it is not the signer's turn, it already signed, or the document cannot be signed.")
            .Produces<SignerDocumentView>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        signer.MapPost("/reject", RejectAsync)
            .WithName("RejectDocument")
            .WithSummary("Reject the document")
            .WithDescription(
                "With a reason of up to 500 characters; the document turns REJECTED at once. 409 when the signer cannot "
                + "reject now.")
            .WithJsonExample("""{ "reason": "The amount is not the one agreed." }""")
            .Produces<SignerDocumentView>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return routes;
    }

    /// <summary>GET /signer/document: the document and only the signer's own data.</summary>
    private static async Task<IResult> GetDocumentAsync(ISignerQueries queries, ICurrentActor currentActor, CancellationToken cancellationToken) =>
        await queries.GetDocumentAsync(SignerId(currentActor), cancellationToken) is { } document
            ? TypedResults.Ok(document)
            : DocumentNotFound();

    /// <summary>GET /signer/document/pdf: the original, while the signer can still sign it (409 otherwise).</summary>
    private static async Task<IResult> DownloadAsync(DownloadDocumentToSign download, CancellationToken cancellationToken) =>
        await download.ExecuteAsync(cancellationToken) is { } pdf
            ? TypedResults.File(pdf.Content, "application/pdf", pdf.FileName)
            : DocumentNotFound();

    /// <summary>
    /// POST /signer/sign: answers 202 with the signer in SIGNING; the worker applies the signature later
    /// (requirement "2. Firma"). 409 when the signer cannot sign now.
    /// </summary>
    private static async Task<IResult> SignAsync(
        SignDocument signDocument, ISignerQueries queries, ICurrentActor currentActor, CancellationToken cancellationToken)
    {
        if (!await signDocument.ExecuteAsync(cancellationToken))
        {
            return DocumentNotFound();
        }

        var document = await queries.GetDocumentAsync(SignerId(currentActor), cancellationToken);
        return TypedResults.Accepted("/signer/document", document);
    }

    /// <summary>POST /signer/reject: the document is REJECTED at once. 409 when the signer cannot reject now.</summary>
    private static async Task<IResult> RejectAsync(
        RejectRequest request,
        RejectDocument rejectDocument,
        ISignerQueries queries,
        ICurrentActor currentActor,
        CancellationToken cancellationToken)
    {
        if (!await rejectDocument.ExecuteAsync(request.Reason!, cancellationToken))
        {
            return DocumentNotFound();
        }

        return TypedResults.Ok(await queries.GetDocumentAsync(SignerId(currentActor), cancellationToken));
    }

    // The Signer policy lets only a signer in.
    private static Guid SignerId(ICurrentActor currentActor) =>
        currentActor.Actor?.Id ?? throw new InvalidOperationException("A signer route needs the signer's token.");

    // The token was valid a moment ago, so this happens only if the document was deleted meanwhile.
    private static IResult DocumentNotFound() =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Document not found");
}
