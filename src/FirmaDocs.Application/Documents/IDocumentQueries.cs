using System.Text.Json;
using FirmaDocs.Application.Listing;
using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Application.Documents;

/// <summary>Read-side queries over documents, with projections instead of the aggregate (ADR 0009).</summary>
public interface IDocumentQueries
{
    /// <summary>A document of the current client (ADR 0008) with its signers and history, or null.</summary>
    Task<DocumentView?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>A page of the current client's documents, newest first, paged by cursor (ADR 0019).</summary>
    Task<Page<DocumentSummary>> ListAsync(DocumentListQuery query, CancellationToken cancellationToken);
}

/// <summary>The detail of a document. Not sealed: support's view adds the client and the deletion mark.</summary>
/// <param name="Version">
/// Grows with every change (ADR 0010). Each notice carries the version it leaves the document in, so the client
/// discards one older than what it already knows (ADR 0020).
/// </param>
/// <param name="TemplateId">The template the document was sent with; it may no longer exist (ADR 0023).</param>
/// <param name="BatchId">The batch the document was sent in, if any (ADR 0024).</param>
public record DocumentView(
    Guid Id,
    string Title,
    string? Description,
    string? DocumentType,
    JsonElement? Metadata,
    SigningOrder SigningOrder,
    Guid? TemplateId,
    Guid? BatchId,
    DateTimeOffset? ExpiresAt,
    DocumentStatus Status,
    FailureReason? FailureReason,
    int Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<SignerView> Signers,
    IReadOnlyList<HistoryEntryView> History);

/// <param name="Role">The signer's place in the flow, such as "RR. HH."; a replacement keeps it (ADR 0023).</param>
/// <param name="TokenExpiresAt">When the signer's current token stops working; null if none was issued (ADR 0016).</param>
/// <param name="SignedAt">When the signer signed; the signature may still be in progress (SIGNING).</param>
/// <param name="SignatureReceipt">The provider's receipt, once the signature is applied (ADR 0013).</param>
/// <param name="ReplacedBy">The signer who took this one's place, once it is REPLACED.</param>
public sealed record SignerView(
    Guid Id,
    string Rut,
    string Name,
    string Email,
    string? Role,
    int Position,
    SignerStatus Status,
    DateTimeOffset? TokenExpiresAt,
    DateTimeOffset? SignedAt,
    string? SignatureReceipt,
    string? RejectionReason,
    Guid? ReplacedBy)
{
    public static SignerView Of(Signer signer)
    {
        ArgumentNullException.ThrowIfNull(signer);
        return new(
            signer.Id,
            signer.Rut.ToString(),
            signer.Name,
            signer.Email.Value,
            signer.Role,
            signer.Position,
            signer.Status,
            signer.TokenExpiresAt,
            signer.SignedAt,
            signer.SignatureReceipt,
            signer.RejectionReason,
            signer.ReplacedById);
    }
}

/// <param name="ActorId">Null when the system did it.</param>
/// <param name="SignerId">The signer the entry is about, when it is about one.</param>
public sealed record HistoryEntryView(
    HistoryEvent Event,
    DocumentStatus? FromStatus,
    DocumentStatus? ToStatus,
    ActorType ActorType,
    Guid? ActorId,
    DateTimeOffset OccurredAt,
    FailureReason? FailureReason,
    Guid? SignerId);
