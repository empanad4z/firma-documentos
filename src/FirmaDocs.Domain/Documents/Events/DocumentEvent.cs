using FirmaDocs.Domain.Actors;

namespace FirmaDocs.Domain.Documents.Events;

/// <summary>
/// Something that happened to a document, with who did it and when. A single piece of Application turns each event
/// into its history entry and its outbox messages, in the same transaction as the change (ADR 0010).
/// </summary>
public abstract record DocumentEvent(Guid DocumentId, Guid ClientId, Actor Actor, DateTimeOffset OccurredAt);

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
