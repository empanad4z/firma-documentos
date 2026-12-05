namespace FirmaDocs.Application.Idempotency;

/// <summary>
/// A request that created something, saved with its response so a retry with the same key gets the same answer.
/// Saved in the same transaction as what it created (ADR 0015).
/// </summary>
/// <param name="Key">A UUID chosen by the client; two clients can use the same one.</param>
/// <param name="Operation">What the key was used for, so the same key cannot mean two different operations.</param>
/// <param name="Fingerprint">SHA-256 of the request's content, to tell a retry from a different request.</param>
/// <param name="Response">The response, serialized as JSON. It carries no secrets, so it can be stored.</param>
public sealed record IdempotencyRecord(
    Guid ClientId,
    Guid Key,
    string Operation,
    string Fingerprint,
    string Response,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt);
