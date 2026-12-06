using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Application.Signing;

/// <summary>What a signer sees with its token: the document and only its own data, not the other signers' (ADR 0009).</summary>
public interface ISignerQueries
{
    /// <summary>The signer's document, or null.</summary>
    Task<SignerDocumentView?> GetDocumentAsync(Guid signerId, CancellationToken cancellationToken);
}

public sealed record SignerDocumentView(
    Guid DocumentId,
    string Title,
    string? Description,
    string? DocumentType,
    DocumentStatus Status,
    SigningOrder SigningOrder,
    DateTimeOffset? ExpiresAt,
    SignerSelfView Signer);

/// <param name="TokenExpiresAt">When the token in use stops working; the client issues a new one (ADR 0016).</param>
public sealed record SignerSelfView(
    Guid Id,
    string Rut,
    string Name,
    string Email,
    string? Role,
    int Position,
    SignerStatus Status,
    DateTimeOffset? SignedAt,
    string? RejectionReason,
    DateTimeOffset? TokenExpiresAt);
