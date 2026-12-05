using FirmaDocs.Domain.Actors;

namespace FirmaDocs.Application.Actors;

public static class CurrentActorExtensions
{
    /// <summary>The client behind the request's API key. The route's policy already required it (ADR 0007).</summary>
    public static Actor RequireClient(this ICurrentActor currentActor) =>
        currentActor.Actor is { Type: ActorType.Client } client
            ? client
            : throw new InvalidOperationException("Only a client can do this.");

    /// <summary>The support person behind the request's API key, on a /support route (ADR 0007).</summary>
    public static Actor RequireSupport(this ICurrentActor currentActor) =>
        currentActor.Actor is { Type: ActorType.Support } support
            ? support
            : throw new InvalidOperationException("Only support can do this.");
}
