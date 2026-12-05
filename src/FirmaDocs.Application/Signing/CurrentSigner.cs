using FirmaDocs.Application.Actors;
using FirmaDocs.Domain.Actors;

namespace FirmaDocs.Application.Signing;

internal static class CurrentSigner
{
    /// <summary>The signer behind the request's token (ADR 0007).</summary>
    public static Actor Require(ICurrentActor currentActor) =>
        currentActor.Actor is { Type: ActorType.Signer } signer
            ? signer
            : throw new InvalidOperationException("Only a signer, with its token, can do this.");
}
