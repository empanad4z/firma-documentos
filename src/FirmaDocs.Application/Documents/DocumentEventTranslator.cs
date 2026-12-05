using FirmaDocs.Application.Jobs;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Documents.Events;

namespace FirmaDocs.Application.Documents;

/// <summary>
/// The single place that turns the document's events into history entries and outbox messages (ADR 0010).
/// Persistence calls it right before saving, so no state changes without leaving both in the same transaction.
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
            []),

        DocumentFailed failed => new(
            History(failed, HistoryEvent.DocumentFailed, failed.From, DocumentStatus.Failed, failed.Reason),
            []),

        _ => throw new NotSupportedException($"No translation for {change.GetType().Name}."),
    };

    private static DocumentHistoryEntry History(
        DocumentEvent change,
        HistoryEvent @event,
        DocumentStatus? from,
        DocumentStatus to,
        FailureReason? reason = null) =>
        new(change.ClientId, change.DocumentId, @event, from, to, change.Actor, change.OccurredAt, reason);
}

/// <summary>What a single domain event leaves behind.</summary>
public sealed record TranslatedEvent(DocumentHistoryEntry History, IReadOnlyList<OutboxMessage> Messages);
