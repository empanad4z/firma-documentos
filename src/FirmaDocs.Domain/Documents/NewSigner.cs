namespace FirmaDocs.Domain.Documents;

/// <summary>A signer as the client sends it when the document is received.</summary>
public sealed record NewSigner(Rut Rut, string Name, Email Email);
