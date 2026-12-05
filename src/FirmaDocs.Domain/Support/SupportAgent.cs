namespace FirmaDocs.Domain.Support;

/// <summary>A person on the platform's support team. Sees every client's documents (docs/estados.md, "Actores").</summary>
public sealed class SupportAgent
{
    public const int NameMaxLength = 200;
    public const int EmailMaxLength = 320;

    public SupportAgent(Guid id, string name, string email, DateTimeOffset createdAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(name.Length, NameMaxLength, nameof(name));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(email.Length, EmailMaxLength, nameof(email));

        Id = id;
        Name = name;
        Email = email;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; }

    public string Email { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}
