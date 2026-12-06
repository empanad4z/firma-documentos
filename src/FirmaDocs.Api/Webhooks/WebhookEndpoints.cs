using FirmaDocs.Api.Authentication;
using FirmaDocs.Api.OpenApi;
using FirmaDocs.Api.Validation;
using FirmaDocs.Application.Actors;
using FirmaDocs.Application.Clients;
using FirmaDocs.Application.Webhooks;
using FirmaDocs.Domain.Clients;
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
            .WithRequestValidation()
            .WithTags("Webhook");

        webhook.MapGet("/", GetAsync)
            .WithName("GetWebhook")
            .WithSummary("Get the notice URL and its secret")
            .Produces<ClientWebhook>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        webhook.MapPut("/", RegisterAsync)
            .WithName("RegisterWebhook")
            .WithSummary("Register or change the notice URL")
            .WithDescription(
                "One URL per client: absolute, http or https, without user or fragment, of up to "
                + $"{Client.WebhookUrlMaxLength} characters. The answer has the secret that signs the notices (Standard "
                + "Webhooks), which stays when the URL changes. In the demo, any http://webhook-receiver:8080/{uuid} "
                + "receives them, and http://localhost:8081/s/{uuid} shows them.")
            .WithJsonExample("""{ "url": "http://webhook-receiver:8080/3f2b8c9e-6a41-4d1f-9b7e-2c5a8e0d4f13" }""")
            .Produces<ClientWebhook>()
            .ProducesValidationProblem();
        webhook.MapDelete("/", RemoveAsync)
            .WithName("RemoveWebhook")
            .WithSummary("Stop the notices")
            .WithDescription("Deletes the URL and its secret; 204 also when there was none.")
            .Produces(StatusCodes.Status204NoContent);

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
