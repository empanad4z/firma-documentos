using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Domain.Templates;

/// <summary>
/// A client's reusable signing flow: the signing order and the roles in order, each with an optional fixed signer,
/// such as "Contrato laboral: trabajador → RR. HH. → gerente" (ADR 0023). A document sent with it gets a copy, so
/// replacing or deleting the template never changes a document already sent.
/// </summary>
public sealed class FlowTemplate
{
    public const int NameMaxLength = 200;
    public const int RoleNameMaxLength = 100;

    /// <summary>A template becomes the signers of one document, so it has the same maximum.</summary>
    public const int MaxRoles = Document.MaxSigners;

    // Used by EF Core when reading from the database.
    private FlowTemplate()
    {
        Name = string.Empty;
        Roles = [];
    }

    private FlowTemplate(Guid id, Guid clientId, DateTimeOffset now)
    {
        Id = id;
        ClientId = clientId;
        CreatedAt = now;
        Name = string.Empty;
        Roles = [];
    }

    public Guid Id { get; private set; }

    /// <summary>Owner of the template. It always comes from the authenticated key (ADR 0008).</summary>
    public Guid ClientId { get; private set; }

    /// <summary>Not unique: a template is identified by its id.</summary>
    public string Name { get; private set; }

    public SigningOrder SigningOrder { get; private set; }

    /// <summary>In signing order. Stored as one JSON value, always read and written with the template (ADR 0023).</summary>
    public IReadOnlyList<TemplateRole> Roles { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>
    /// The client saves a new template. The request's shape was already validated by the API (ADR 0011), so a broken
    /// rule here is a programming error.
    /// </summary>
    public static FlowTemplate Create(Guid id, TemplateDefinition definition, Actor client, DateTimeOffset now)
    {
        RequireActor(client);
        var template = new FlowTemplate(id, client.Id, now);
        template.Define(definition, now);
        return template;
    }

    /// <summary>The client replaces the whole definition. Documents already sent keep their own copy (ADR 0023).</summary>
    public void Replace(TemplateDefinition definition, Actor client, DateTimeOffset now)
    {
        RequireActor(client);

        // The tenant filter finds only the client's own templates (ADR 0008), so another client here is a programming error.
        if (client.Id != ClientId)
        {
            throw new ArgumentException("Only the template's client can replace it.", nameof(client));
        }

        Define(definition, now);
    }

    private void Define(TemplateDefinition definition, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentException.ThrowIfNullOrWhiteSpace(definition.Name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(definition.Name.Length, NameMaxLength, nameof(definition));
        ArgumentNullException.ThrowIfNull(definition.Roles);

        var roles = definition.Roles;
        if (roles.Count is 0 or > MaxRoles)
        {
            throw new ArgumentException($"A template has between 1 and {MaxRoles} roles.", nameof(definition));
        }

        foreach (var role in roles)
        {
            ArgumentNullException.ThrowIfNull(role);
            ArgumentException.ThrowIfNullOrWhiteSpace(role.Name);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(role.Name.Length, RoleNameMaxLength, nameof(definition));
            if (role.Signer is { } signer)
            {
                ArgumentNullException.ThrowIfNull(signer.Rut);
                ArgumentNullException.ThrowIfNull(signer.Email);
                ArgumentException.ThrowIfNullOrWhiteSpace(signer.Name);
                ArgumentOutOfRangeException.ThrowIfGreaterThan(signer.Name.Length, Signer.NameMaxLength, nameof(definition));
            }
        }

        if (roles.DistinctBy(role => role.Name, StringComparer.OrdinalIgnoreCase).Count() != roles.Count)
        {
            throw new ArgumentException("A role name cannot appear twice in the same template, whatever its case.", nameof(definition));
        }

        var fixedRuts = roles.Where(role => role.Signer is not null).Select(role => role.Signer!.Rut).ToList();
        if (fixedRuts.Distinct().Count() != fixedRuts.Count)
        {
            throw new ArgumentException("A RUT cannot be the fixed signer of two roles.", nameof(definition));
        }

        Name = definition.Name;
        SigningOrder = definition.SigningOrder;
        Roles = [.. roles];
        UpdatedAt = now;
    }

    private static void RequireActor(Actor actor)
    {
        if (actor.Type != ActorType.Client)
        {
            throw new ArgumentException($"Only {ActorType.Client} can do this, not {actor.Type}.", nameof(actor));
        }
    }
}
