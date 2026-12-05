namespace FirmaDocs.Domain.Clients;

/// <summary>A company that sends documents for signature. Its data is isolated from other clients (ADR 0008).</summary>
public sealed class Client
{
    public const int NameMaxLength = 200;

    public Client(Guid id, string name, DateTimeOffset createdAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(name.Length, NameMaxLength, nameof(name));

        Id = id;
        Name = name;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}
