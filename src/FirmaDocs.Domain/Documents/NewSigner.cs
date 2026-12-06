namespace FirmaDocs.Domain.Documents;

/// <summary>A signer as the client sends it when the document is received.</summary>
/// <param name="Role">The signer's place in the flow, such as "RR. HH."; the template's role when one is used (ADR 0023).</param>
public sealed record NewSigner(Rut Rut, string Name, Email Email, string? Role = null);
