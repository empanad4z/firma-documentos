namespace FirmaDocs.Domain.Actors;

/// <summary>
/// The authenticated caller or internal process behind an operation.
/// The history records it as "who did it" (ADR 0007, ADR 0010).
/// </summary>
public readonly record struct Actor(ActorType Type, Guid Id);
