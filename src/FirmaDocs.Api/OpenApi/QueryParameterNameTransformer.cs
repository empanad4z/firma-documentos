using System.Text.Json;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace FirmaDocs.Api.OpenApi;

/// <summary>
/// Names the query parameters in camelCase, as the usage guide and the validation errors do (createdFrom, not CreatedFrom).
/// The listings bind them from records whose properties are in PascalCase; binding ignores the case either way.
/// </summary>
internal sealed class QueryParameterNameTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        foreach (var parameter in operation.Parameters?.OfType<OpenApiParameter>() ?? [])
        {
            if (parameter is { In: ParameterLocation.Query, Name: { } name })
            {
                parameter.Name = JsonNamingPolicy.CamelCase.ConvertName(name);
            }
        }

        return Task.CompletedTask;
    }
}
