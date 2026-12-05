using FirmaDocs.Domain.Actors;

namespace FirmaDocs.Domain.Documents.Events;

/// <summary>
/// Something that happened to a document, with who did it and when. A single piece of Application turns each event
/// into its history entry and its outbox messages, in the same transaction as the change (ADR 0010).
/// </summary>
public abstract record DocumentEvent(Guid DocumentId, Guid ClientId, Actor Actor, DateTimeOffset OccurredAt)
{
    /// <summary>
    /// The document's version right after this change, set by the document when it records the event. It is the
    /// event's place in the history: events saved together share the moment, not the version.
    /// </summary>
    public int Version { get; init; }
}

/// <summary>The client sent the document. It starts in RECEIVED, waiting to be prepared.</summary>
public sealed record DocumentReceived(Guid DocumentId, Guid ClientId, Actor Actor, DateTimeOffset OccurredAt)
    : DocumentEvent(DocumentId, ClientId, Actor, OccurredAt);

/// <summary>The PDF is valid and the flow is open: RECEIVED to IN_PROGRESS.</summary>
public sealed record DocumentPrepared(Guid DocumentId, Guid ClientId, Actor Actor, DateTimeOffset OccurredAt)
    : DocumentEvent(DocumentId, ClientId, Actor, OccurredAt);

/// <summary>The client issued a new token for a signer, replacing the previous one. No state changes (ADR 0016).</summary>
public sealed record SignerTokenIssued(
    Guid DocumentId,
    Guid ClientId,
    Actor Actor,
    DateTimeOffset OccurredAt,
    Guid SignerId,
    DateTimeOffset TokenExpiresAt)
    : DocumentEvent(DocumentId, ClientId, Actor, OccurredAt);

/// <summary>Preparing the document or applying a signature failed: the document is now FAILED.</summary>
public sealed record DocumentFailed(
    Guid DocumentId,
    Guid ClientId,
    Actor Actor,
    DateTimeOffset OccurredAt,
    DocumentStatus From,
    FailureReason Reason)
    : DocumentEvent(DocumentId, ClientId, Actor, OccurredAt);

/// <summary>A signer signed: PENDING to SIGNING. The signature is applied later, by the worker (ADR 0005).</summary>
public sealed record SignatureRequested(Guid DocumentId, Guid ClientId, Actor Actor, DateTimeOffset OccurredAt, Guid SignerId)
    : DocumentEvent(DocumentId, ClientId, Actor, OccurredAt);

/// <summary>The provider applied a signer's signature: SIGNING to SIGNED.</summary>
public sealed record SignatureApplied(Guid DocumentId, Guid ClientId, Actor Actor, DateTimeOffset OccurredAt, Guid SignerId)
    : DocumentEvent(DocumentId, ClientId, Actor, OccurredAt);

/// <summary>The last signature was applied and the signed copy exists: IN_PROGRESS to COMPLETED.</summary>
public sealed record DocumentCompleted(Guid DocumentId, Guid ClientId, Actor Actor, DateTimeOffset OccurredAt)
    : DocumentEvent(DocumentId, ClientId, Actor, OccurredAt);

/// <summary>A signer rejected, giving a reason: IN_PROGRESS to REJECTED.</summary>
public sealed record DocumentRejected(Guid DocumentId, Guid ClientId, Actor Actor, DateTimeOffset OccurredAt, Guid SignerId)
    : DocumentEvent(DocumentId, ClientId, Actor, OccurredAt);

/// <summary>A signature could not be applied: the signer and the document are now FAILED.</summary>
public sealed record SignatureFailed(
    Guid DocumentId,
    Guid ClientId,
    Actor Actor,
    DateTimeOffset OccurredAt,
    Guid SignerId,
    DocumentStatus From,
    FailureReason Reason)
    : DocumentEvent(DocumentId, ClientId, Actor, OccurredAt);

/// <summary>The client cancelled the document: the flow stopped and the document is CANCELLED.</summary>
public sealed record DocumentCancelled(Guid DocumentId, Guid ClientId, Actor Actor, DateTimeOffset OccurredAt, DocumentStatus From)
    : DocumentEvent(DocumentId, ClientId, Actor, OccurredAt);

/// <summary>The client deleted a finished document. Its state does not change (docs/estados.md, "Estados").</summary>
public sealed record DocumentDeleted(Guid DocumentId, Guid ClientId, Actor Actor, DateTimeOffset OccurredAt)
    : DocumentEvent(DocumentId, ClientId, Actor, OccurredAt);

/// <summary>The client changed the document's data. Its state does not change.</summary>
public sealed record DocumentUpdated(Guid DocumentId, Guid ClientId, Actor Actor, DateTimeOffset OccurredAt)
    : DocumentEvent(DocumentId, ClientId, Actor, OccurredAt);

/// <summary>The client replaced a signer, who is now REPLACED, with a new one in the same position and state.</summary>
public sealed record SignerReplaced(
    Guid DocumentId,
    Guid ClientId,
    Actor Actor,
    DateTimeOffset OccurredAt,
    Guid SignerId,
    Guid ReplacementId)
    : DocumentEvent(DocumentId, ClientId, Actor, OccurredAt);

/// <summary>The expiration date passed with signers still pending: the document is EXPIRED.</summary>
public sealed record DocumentExpired(Guid DocumentId, Guid ClientId, Actor Actor, DateTimeOffset OccurredAt, DocumentStatus From)
    : DocumentEvent(DocumentId, ClientId, Actor, OccurredAt);

/// <summary>
/// Support retried a FAILED document: RECEIVED again if the preparation failed, or IN_PROGRESS with the given signers
/// SIGNING again. Each needs a new job (ADR 0005).
/// </summary>
public sealed record DocumentRetried(
    Guid DocumentId,
    Guid ClientId,
    Actor Actor,
    DateTimeOffset OccurredAt,
    DocumentStatus To,
    IReadOnlyList<Guid> SignerIds)
    : DocumentEvent(DocumentId, ClientId, Actor, OccurredAt);
