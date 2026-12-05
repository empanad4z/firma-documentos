namespace FirmaDocs.Application.Signing;

/// <summary>
/// Builds the signed copy: the original's pages plus a final signature page (ADR 0013, ADR 0014).
/// </summary>
public interface ISignedCopyGenerator
{
    /// <param name="original">The original PDF, which the worker already found readable when preparing it.</param>
    /// <returns>The new PDF, positioned at its start.</returns>
    Stream Generate(Stream original, SignaturePage page);
}

/// <summary>What the signature page lists, signer by signer, together with the original's SHA-256.</summary>
public sealed record SignaturePage(
    Guid DocumentId,
    string Title,
    string OriginalSha256,
    DateTimeOffset CompletedAt,
    IReadOnlyList<SignaturePageSigner> Signers);

public sealed record SignaturePageSigner(string Name, string Rut, DateTimeOffset SignedAt, string Receipt);
