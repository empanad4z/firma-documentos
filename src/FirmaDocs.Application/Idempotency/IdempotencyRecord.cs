namespace FirmaDocs.Application.Idempotency;

/// <summary>
/// A request that created something, saved with its response so a retry with the same key gets the same answer.
/// Saved in the same transaction as what it created.
/// </summary>
/// <param name="Operation">What the key was used for, so the same key cannot mean two different operations.</param>
/// <param name="Fingerprint">SHA-256 of the request's content, to tell a retry from a different request.</param>
/// <param name="Response">The response, serialized as JSON. It carries no secrets, so it can be stored.</param>
public sealed record IdempotencyRecord(
    Guid ClientId,
    string Key,
    string Operation,
    string Fingerprint,
    string Response,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt)
{
    /// <summary>Longest key accepted; a UUID takes 36 characters.</summary>
    public const int KeyMaxLength = 255;
}
