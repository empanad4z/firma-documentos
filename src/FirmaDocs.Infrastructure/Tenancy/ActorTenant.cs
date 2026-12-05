using FirmaDocs.Application.Actors;
using FirmaDocs.Application.Tenancy;

namespace FirmaDocs.Infrastructure.Tenancy;

/// <summary>
/// In the API the current client is the one behind the authenticated key or, for a signer, the client of the
/// document its token belongs to; never one taken from the body or the route (ADR 0008). Support and anonymous
/// requests have none.
/// </summary>
internal sealed class ActorTenant(ICurrentActor currentActor) : ICurrentTenant
{
    public Guid? ClientId => currentActor.ClientId;
}
