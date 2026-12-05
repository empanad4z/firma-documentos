using FirmaDocs.Application.Actors;
using FirmaDocs.Application.Tenancy;
using FirmaDocs.Domain.Actors;

namespace FirmaDocs.Infrastructure.Tenancy;

/// <summary>
/// In the API the current client is the one behind the authenticated key, never one taken from the body or the
/// route (ADR 0008). Support and anonymous requests have none.
/// </summary>
internal sealed class ActorTenant(ICurrentActor currentActor) : ICurrentTenant
{
    public Guid? ClientId => currentActor.Actor is { Type: ActorType.Client } client ? client.Id : null;
}
