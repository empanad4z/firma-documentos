using FirmaDocs.Application.Jobs;
using FirmaDocs.Application.Notices;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Documents.Events;

namespace FirmaDocs.Application.Documents;

/// <summary>
/// The single place that turns the document's events into history entries and outbox messages (ADR 0010): the jobs for
/// the worker and the notices for the client (ADR 0020). Persistence calls it right before saving, so no state changes
/// without leaving all of them in the same transaction.
/// </summary>
public static class DocumentEventTranslator
{
    /// <param name="traceId">Trace of the current operation, carried by the jobs so their logs can be followed.</param>
    public static TranslatedEvent Translate(DocumentEvent change, string? traceId) => change switch
    {
        // Receiving does not notify the client: the response already says so (README, "Supuestos").
        DocumentReceived received => new(
            History(received, HistoryEvent.DocumentReceived, from: null, to: DocumentStatus.Received),
            [OutboxMessage.Job(JobTypes.PrepareDocument, received.ClientId, received.DocumentId, traceId, received.OccurredAt)]),

        DocumentPrepared prepared => new(
            History(prepared, HistoryEvent.DocumentPrepared, DocumentStatus.Received, DocumentStatus.InProgress),
            [StatusChanged(prepared, DocumentStatus.Received, DocumentStatus.InProgress, traceId)]),

        DocumentFailed failed => new(
            History(failed, HistoryEvent.DocumentFailed, failed.From, DocumentStatus.Failed, failed.Reason),
            [StatusChanged(failed, failed.From, DocumentStatus.Failed, traceId, failed.Reason)]),

        // The client asked for it, so it is not notified (ADR 0016). No state changes.
        SignerTokenIssued issued => new(
            History(issued, HistoryEvent.SignerTokenIssued, from: null, to: null, signerId: issued.SignerId),
            []),

        // The signer signed: the worker applies the signature through the queue (ADR 0005).
        SignatureRequested requested => new(
            History(requested, HistoryEvent.SignatureRequested, from: null, to: null, signerId: requested.SignerId),
            [OutboxMessage.Job(JobTypes.ApplySignature, requested.ClientId, requested.DocumentId, traceId, requested.OccurredAt, requested.SignerId)]),

        // Notified although the document's state does not change, so in a flow in order the client knows when to issue
        // the next signer's token (ADR 0020).
        SignatureApplied applied => new(
            History(applied, HistoryEvent.SignatureApplied, from: null, to: null, signerId: applied.SignerId),
            [OutboxMessage.Notice(
                NoticeTypes.SignatureApplied,
                applied.ClientId,
                applied.DocumentId,
                NoticePayload.SignatureApplied(applied.DocumentId, applied.Version, applied.SignerId, applied.OccurredAt),
                traceId,
                applied.OccurredAt)]),

        // Another signature failing while the document is already FAILED changes no state, so it does not notify.
        SignatureFailed failed => new(
            History(failed, HistoryEvent.SignatureFailed, failed.From, DocumentStatus.Failed, failed.Reason, failed.SignerId),
            failed.From == DocumentStatus.Failed ? [] : [StatusChanged(failed, failed.From, DocumentStatus.Failed, traceId, failed.Reason)]),

        DocumentCompleted completed => new(
            History(completed, HistoryEvent.DocumentCompleted, DocumentStatus.InProgress, DocumentStatus.Completed),
            [StatusChanged(completed, DocumentStatus.InProgress, DocumentStatus.Completed, traceId)]),

        DocumentRejected rejected => new(
            History(rejected, HistoryEvent.DocumentRejected, DocumentStatus.InProgress, DocumentStatus.Rejected, signerId: rejected.SignerId),
            [StatusChanged(rejected, DocumentStatus.InProgress, DocumentStatus.Rejected, traceId)]),

        DocumentCancelled cancelled => new(
            History(cancelled, HistoryEvent.DocumentCancelled, cancelled.From, DocumentStatus.Cancelled),
            [StatusChanged(cancelled, cancelled.From, DocumentStatus.Cancelled, traceId)]),

        // Deleting, updating and replacing a signer change no state and the client asked for them: no notice (ADR 0020).
        DocumentDeleted deleted => new(History(deleted, HistoryEvent.DocumentDeleted, from: null, to: null), []),

        DocumentUpdated updated => new(History(updated, HistoryEvent.DocumentUpdated, from: null, to: null), []),

        // The entry is about the replaced signer; the detail shows who replaced it (Signer.ReplacedById).
        SignerReplaced replaced => new(
            History(replaced, HistoryEvent.SignerReplaced, from: null, to: null, signerId: replaced.SignerId),
            []),

        DocumentExpired expired => new(
            History(expired, HistoryEvent.DocumentExpired, expired.From, DocumentStatus.Expired),
            [StatusChanged(expired, expired.From, DocumentStatus.Expired, traceId)]),

        // A retry needs new jobs, each with its own automatic attempts (ADR 0005): the preparation again, or the
        // signature of every signer that failed.
        DocumentRetried retried => new(
            History(retried, HistoryEvent.DocumentRetried, DocumentStatus.Failed, retried.To),
            [
                StatusChanged(retried, DocumentStatus.Failed, retried.To, traceId),
                .. retried.To == DocumentStatus.Received
                    ? [OutboxMessage.Job(JobTypes.PrepareDocument, retried.ClientId, retried.DocumentId, traceId, retried.OccurredAt)]
                    : retried.SignerIds.Select(signerId => OutboxMessage.Job(
                        JobTypes.ApplySignature, retried.ClientId, retried.DocumentId, traceId, retried.OccurredAt, signerId)),
            ]),

        _ => throw new NotSupportedException($"No translation for {change.GetType().Name}."),
    };

    private static DocumentHistoryEntry History(
        DocumentEvent change,
        HistoryEvent @event,
        DocumentStatus? from,
        DocumentStatus? to,
        FailureReason? reason = null,
        Guid? signerId = null) =>
        new(change.ClientId, change.DocumentId, change.Version, @event, from, to, change.Actor, change.OccurredAt, reason, signerId);

    /// <summary>The "document.status_changed" notice of a change with a notice in docs/estados.md (ADR 0020).</summary>
    private static OutboxMessage StatusChanged(
        DocumentEvent change, DocumentStatus from, DocumentStatus to, string? traceId, FailureReason? reason = null) =>
        OutboxMessage.Notice(
            NoticeTypes.DocumentStatusChanged,
            change.ClientId,
            change.DocumentId,
            NoticePayload.StatusChanged(change.DocumentId, change.Version, from, to, reason, change.OccurredAt),
            traceId,
            change.OccurredAt);
}

/// <summary>What a single domain event leaves behind.</summary>
public sealed record TranslatedEvent(DocumentHistoryEntry History, IReadOnlyList<OutboxMessage> Messages);
