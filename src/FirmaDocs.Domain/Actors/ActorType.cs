namespace FirmaDocs.Domain.Actors;

/// <summary>Who can act on a document (docs/estados.md, "Actores").</summary>
public enum ActorType
{
    Client,
    Support,
    Signer,
    System,
}
