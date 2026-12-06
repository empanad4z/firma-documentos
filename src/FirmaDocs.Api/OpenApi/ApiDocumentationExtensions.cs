namespace FirmaDocs.Api.OpenApi;

/// <summary>
/// The OpenAPI document at /openapi/v1.json and Swagger UI at /swagger, to browse and try the whole API. Both exist only
/// when OpenApi:Enabled is true, which Development and the demo compose do; production publishes them only if its
/// operator turns it on.
/// </summary>
public static class ApiDocumentationExtensions
{
    public const string EnabledSetting = "OpenApi:Enabled";
    public const string DocumentPath = "/openapi/v1.json";
    public const string UiPath = "swagger";

    public static IServiceCollection AddApiDocumentation(this IServiceCollection services) =>
        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer<ApiDocumentTransformer>();
            options.AddOperationTransformer<SecurityRequirementTransformer>();
            options.AddOperationTransformer<QueryParameterNameTransformer>();
        });

    /// <summary>
    /// Serves Swagger UI's files. Called before the authentication and authorization middleware: the fallback policy
    /// closes every request that reaches them, endpoint or not, and the UI is a public page (ADR 0007).
    /// </summary>
    public static WebApplication UseApiDocumentationUi(this WebApplication app)
    {
        if (IsEnabled(app))
        {
            app.UseSwaggerUI(options =>
            {
                options.SwaggerEndpoint(DocumentPath, "FirmaDocs API");
                options.RoutePrefix = UiPath;
                options.DocumentTitle = "FirmaDocs API";
                options.DisplayRequestDuration();
            });
        }

        return app;
    }

    /// <summary>The document is public: it describes the routes, never a key or a client's data.</summary>
    public static WebApplication MapApiDocumentation(this WebApplication app)
    {
        if (IsEnabled(app))
        {
            // The default route, /openapi/{documentName}.json, serves the only document, v1, at DocumentPath.
            app.MapOpenApi().AllowAnonymous();
        }

        return app;
    }

    private static bool IsEnabled(WebApplication app) => app.Configuration.GetValue<bool>(EnabledSetting);
}
