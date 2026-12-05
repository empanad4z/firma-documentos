namespace FirmaDocs.Domain.Documents;

/// <summary>
/// What the signing provider returns for a signature over the original PDF's SHA-256 (ADR 0013, ADR 0017).
/// It is stored on the signer and listed on the signed copy's signature page.
/// </summary>
/// <param name="Id">The provider's receipt, for example "sim_…" from the simulated one.</param>
/// <param name="IssuedAt">When the provider applied the signature.</param>
public sealed record SignatureReceipt(string Id, DateTimeOffset IssuedAt)
{
    public const int IdMaxLength = 100;

    public string Id { get; } = !string.IsNullOrWhiteSpace(Id) && Id.Length <= IdMaxLength
        ? Id
        : throw new ArgumentException($"A receipt id has between 1 and {IdMaxLength} characters.", nameof(Id));
}
