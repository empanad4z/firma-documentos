using FirmaDocs.Api.Authentication;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace FirmaDocs.Api.OpenApi;

/// <summary>
/// The document's description and its two credentials (ADR 0007): the X-Api-Key of a client or support agent, and the
/// X-Signer-Token of a signer. <see cref="SecurityRequirementTransformer"/> says which one each operation takes.
/// </summary>
internal sealed class ApiDocumentTransformer : IOpenApiDocumentTransformer
{
    private const string Description = """
        Receives PDF documents for signing, processes them asynchronously through a queue, and lets clients manage them.

        **Authentication.** Clients and support agents send their API key in `X-Api-Key` (`fdk_…`); the demo keys are
        in the README. A signer sends the token the client issues with
        `POST /documents/{documentId}/signers/{signerId}/token` in `X-Signer-Token` (`fds_…`); in the demo, that token
        also arrives at `GET /demo/mailbox`. Use **Authorize** to set both: each operation sends only the one it takes.

        **Main flow.** Send a document (`POST /documents`, 202 in `RECEIVED`), wait until it is `IN_PROGRESS`, issue a
        token for each signer, sign with it (`POST /signer/sign`, 202), and download the signed copy once it is
        `COMPLETED` (`GET /documents/{id}/signed`). Register a URL with `PUT /webhook` to be notified of each change.

        **Conventions.** Enums travel as `SNAKE_CASE_UPPER` (`IN_PROGRESS`, `SEQUENTIAL`). Errors are problem details
        (RFC 9457) with the request's `traceId`; a 400 names each wrong field as the JSON does (`signers[0].rut`), and a
        409 carries a `code`: the document's state does not allow the operation, or `CONCURRENCY_CONFLICT` when another
        one changed it at the same time. Another client's resource answers 404.
        """;

    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        document.Info = new OpenApiInfo { Title = "FirmaDocs API", Version = "v1", Description = Description };

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[ApiKeyAuthenticationHandler.SchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Header,
            Name = ApiKeyAuthenticationHandler.HeaderName,
            Description = "The API key of a client or a support agent: fdk_ followed by 43 characters.",
        };
        document.Components.SecuritySchemes[SignerTokenAuthenticationHandler.SchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Header,
            Name = SignerTokenAuthenticationHandler.HeaderName,
            Description = "A signer's token, issued by the client (POST /documents/{documentId}/signers/{signerId}/token): fds_….",
        };

        return Task.CompletedTask;
    }
}
