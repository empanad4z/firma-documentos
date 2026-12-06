using FirmaDocs.Application.Actors;
using FirmaDocs.Domain.Actors;

namespace FirmaDocs.Api.Me;

public static class MeEndpoints
{
    /// <summary>GET /me: who the key belongs to. Any authenticated actor.</summary>
    public static IEndpointRouteBuilder MapMeEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/me", (ICurrentActor currentActor) =>
                currentActor.Actor is { } actor
                    ? Results.Ok(new MeResponse(actor.Type, actor.Id))
                    : Results.Unauthorized())
            .RequireAuthorization()
            .WithName("GetMe")
            .WithTags("Account")
            .WithSummary("Who the key or token belongs to")
            .Produces<MeResponse>();

        return routes;
    }
}

public sealed record MeResponse(ActorType ActorType, Guid ActorId);
