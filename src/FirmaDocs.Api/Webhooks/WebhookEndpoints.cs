using FirmaDocs.Api.Authentication;
using FirmaDocs.Api.Validation;
using FirmaDocs.Application.Actors;
using FirmaDocs.Application.Clients;
using FirmaDocs.Application.Webhooks;
using FluentValidation;

namespace FirmaDocs.Api.Webhooks;

/// <summary>
/// Routes of a client over its notice URL, under /webhook with the Client policy (ADR 0020). The client is always the
/// one behind the key (ADR 0008).
/// </summary>
public static class WebhookEndpoints
{
    public static IServiceCollection AddWebhookEndpoints(this IServiceCollection services)
    {
        services.AddScoped<RegisterWebhook>();
        services.AddScoped<RemoveWebhook>();
        services.AddSingleton<IValidator<WebhookRequest>, WebhookRequestValidator>();
        return services;
    }

    public static IEndpointRouteBuilder MapWebhookEndpoints(this IEndpointRouteBuilder routes)
    {
        var webhook = routes.MapGroup("/webhook")
            .RequireAuthorization(AuthorizationPolicies.Client)
            .WithRequestValidation();

        webhook.MapGet("/", GetAsync).WithName("GetWebhook");
        webhook.MapPut("/", RegisterAsync).WithName("RegisterWebhook");
        webhook.MapDelete("/", RemoveAsync).WithName("RemoveWebhook");

        return routes;
    }

    /// <summary>GET /webhook: the URL and its secret, or 404 when the client has none.</summary>
    private static async Task<IResult> GetAsync(ICurrentActor currentActor, IClientQueries clients, CancellationToken cancellationToken) =>
        await clients.GetWebhookAsync(currentActor.RequireClient().Id, cancellationToken) is { } webhook
            ? TypedResults.Ok(webhook)
            : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No notice URL registered");

    /// <summary>
    /// PUT /webhook: registers or changes the URL and answers it with the secret that signs the notices, read back as
    /// GET shows it.
    /// </summary>
    private static async Task<IResult> RegisterAsync(
        WebhookRequest request,
        RegisterWebhook register,
        ICurrentActor currentActor,
        IClientQueries clients,
        CancellationToken cancellationToken)
    {
        await register.ExecuteAsync(request.ToUri(), cancellationToken);
        return TypedResults.Ok(await clients.GetWebhookAsync(currentActor.RequireClient().Id, cancellationToken));
    }

    /// <summary>DELETE /webhook: stops the notices; 204 also when there was no URL.</summary>
    private static async Task<IResult> RemoveAsync(RemoveWebhook remove, CancellationToken cancellationToken)
    {
        await remove.ExecuteAsync(cancellationToken);
        return TypedResults.NoContent();
    }
}
