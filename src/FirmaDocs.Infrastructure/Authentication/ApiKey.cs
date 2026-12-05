namespace FirmaDocs.Infrastructure.Authentication;

/// <summary>
/// An API key of a client or a support agent. Only its hash and its first characters are stored (ADR 0007).
/// Each owner can have several keys, so they can be rotated without downtime.
/// </summary>
public sealed class ApiKey
{
    // Used by EF Core when reading from the database.
    private ApiKey()
    {
        KeyHash = [];
        KeyPrefix = string.Empty;
    }

    private ApiKey(string key, Guid? clientId, Guid? supportAgentId, DateTimeOffset createdAt)
    {
        if (!ApiKeyFormat.IsWellFormed(key))
        {
            throw new ArgumentException($"An API key must be '{ApiKeyFormat.Prefix}' followed by 43 base64url characters.", nameof(key));
        }

        Id = Guid.CreateVersion7(createdAt);
        KeyHash = ApiKeyHasher.Hash(key);
        KeyPrefix = ApiKeyFormat.DisplayPrefix(key);
        ClientId = clientId;
        SupportAgentId = supportAgentId;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public byte[] KeyHash { get; private set; }

    public string KeyPrefix { get; private set; }

    public Guid? ClientId { get; private set; }

    public Guid? SupportAgentId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public bool IsRevoked => RevokedAt is not null;

    public static ApiKey ForClient(Guid clientId, string key, DateTimeOffset createdAt) =>
        new(key, clientId, supportAgentId: null, createdAt);

    public static ApiKey ForSupportAgent(Guid supportAgentId, string key, DateTimeOffset createdAt) =>
        new(key, clientId: null, supportAgentId, createdAt);

    public void Revoke(DateTimeOffset revokedAt) => RevokedAt ??= revokedAt;
}
