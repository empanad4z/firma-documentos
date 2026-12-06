using FirmaDocs.Api.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace FirmaDocs.Api.OpenApi;

/// <summary>
/// Gives each operation the credential its policy takes (ADR 0007), read from the endpoint's metadata so that it cannot
/// drift from the routes: Signer takes X-Signer-Token; Client and Support take X-Api-Key; an endpoint without a policy
/// takes either; an anonymous one, none. Swagger UI then sends only that header, even with both set in Authorize.
/// </summary>
internal sealed class SecurityRequirementTransformer : IOpenApiOperationTransformer
{
    public async Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        if (metadata.OfType<IAllowAnonymous>().Any())
        {
            return;
        }

        var policies = metadata.OfType<IAuthorizeData>().Select(data => data.Policy).OfType<string>().ToList();
        var schemes = policies.Count == 0
            ? [ApiKeyAuthenticationHandler.SchemeName, SignerTokenAuthenticationHandler.SchemeName]
            : policies.Select(policy => policy == AuthorizationPolicies.Signer
                    ? SignerTokenAuthenticationHandler.SchemeName
                    : ApiKeyAuthenticationHandler.SchemeName)
                .Distinct()
                .ToList();

        // One requirement per scheme: any one of them is enough.
        operation.Security = [.. schemes.Select(scheme => new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference(scheme, context.Document)] = [],
        })];

        var problem = await context.GetOrCreateSchemaAsync(typeof(ProblemDetails), cancellationToken: cancellationToken);
        operation.Responses ??= [];
        operation.Responses.TryAdd("401", Problem(problem, "No credential, or one that is invalid, revoked, replaced by a newer one or expired."));
        if (policies.Count > 0)
        {
            operation.Responses.TryAdd("403", Problem(problem, "A valid credential of an actor that cannot use this route."));
        }
    }

    private static OpenApiResponse Problem(IOpenApiSchema schema, string description) =>
        new()
        {
            Description = description,
            Content = new Dictionary<string, OpenApiMediaType> { ["application/problem+json"] = new() { Schema = schema } },
        };
}
