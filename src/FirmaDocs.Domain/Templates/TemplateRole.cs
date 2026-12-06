using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Domain.Templates;

/// <summary>A place in a flow template, such as "RR. HH." (ADR 0023).</summary>
/// <param name="Signer">The person who always takes this role, or null when each document says who does.</param>
public sealed record TemplateRole(string Name, NewSigner? Signer = null);

/// <summary>Everything a client defines in a flow template, to create it or to replace it whole (ADR 0023).</summary>
/// <param name="Roles">In signing order: in a sequential flow, the first role signs first.</param>
public sealed record TemplateDefinition(string Name, SigningOrder SigningOrder, IReadOnlyList<TemplateRole> Roles);
