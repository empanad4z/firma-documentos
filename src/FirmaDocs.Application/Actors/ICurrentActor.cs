using FirmaDocs.Domain.Actors;

namespace FirmaDocs.Application.Actors;

/// <summary>
/// Who is acting in the current operation (ADR 0007, ADR 0008). The API takes it from the authenticated key;
/// the rest of the system only reads this port, so changing the authentication method does not touch use cases.
/// </summary>
public interface ICurrentActor
{
    /// <summary>The current actor, or null when nobody is authenticated.</summary>
    Actor? Actor { get; }

    /// <summary>
    /// The client whose data the actor works on: the client itself or, for a signer, the client of its document.
    /// Null for support and anonymous requests (ADR 0008).
    /// </summary>
    Guid? ClientId { get; }
}
