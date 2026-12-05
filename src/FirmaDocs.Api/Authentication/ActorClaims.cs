using System.Security.Claims;
using FirmaDocs.Application.Authentication;
using FirmaDocs.Domain.Actors;

namespace FirmaDocs.Api.Authentication;

/// <summary>How the actor travels inside the <see cref="ClaimsPrincipal"/> (ADR 0007).</summary>
public static class ActorClaims
{
    public const string ActorType = "actor_type";
    public const string ActorId = "actor_id";

    public static ClaimsIdentity CreateIdentity(AuthenticatedActor authenticated, string authenticationType)
    {
        var role = RoleOf(authenticated.Actor.Type);
        return new ClaimsIdentity(
            [
                new Claim(ActorType, role),
                new Claim(ActorId, authenticated.Actor.Id.ToString()),
                new Claim(ClaimTypes.Role, role),
                new Claim(ClaimTypes.Name, authenticated.Name),
            ],
            authenticationType,
            ClaimTypes.Name,
            ClaimTypes.Role);
    }

    public static Actor? Read(ClaimsPrincipal? principal)
    {
        if (principal?.Identity?.IsAuthenticated is not true)
        {
            return null;
        }

        var type = principal.FindFirstValue(ActorType) switch
        {
            Roles.Client => Domain.Actors.ActorType.Client,
            Roles.Support => Domain.Actors.ActorType.Support,
            _ => (ActorType?)null,
        };

        return type is { } actorType && Guid.TryParse(principal.FindFirstValue(ActorId), out var id)
            ? new Actor(actorType, id)
            : null;
    }

    /// <summary>The client whose data the actor works on (<see cref="Application.Actors.ICurrentActor.ClientId"/>).</summary>
    public static Guid? ReadClientId(ClaimsPrincipal? principal) =>
        Read(principal) is { Type: Domain.Actors.ActorType.Client } client ? client.Id : null;

    private static string RoleOf(ActorType type) => type switch
    {
        Domain.Actors.ActorType.Client => Roles.Client,
        Domain.Actors.ActorType.Support => Roles.Support,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Only clients and support use API keys."),
    };
}

public static class Roles
{
    public const string Client = "client";
    public const string Support = "support";
}
