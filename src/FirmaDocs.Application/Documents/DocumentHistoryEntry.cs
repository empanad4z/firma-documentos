using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Application.Documents;

/// <summary>
/// One line of a document's history: what happened, when and who did it (requirement "5. Gestión de documentos").
/// Written only by <see cref="DocumentEventTranslator"/>, in the same transaction as the change.
/// </summary>
public sealed class DocumentHistoryEntry
{
    // Used by EF Core when reading from the database.
    private DocumentHistoryEntry()
    {
    }

    public DocumentHistoryEntry(
        Guid clientId,
        Guid documentId,
        int version,
        HistoryEvent @event,
        DocumentStatus? fromStatus,
        DocumentStatus? toStatus,
        Actor actor,
        DateTimeOffset occurredAt,
        FailureReason? failureReason = null,
        Guid? signerId = null)
    {
        Id = Guid.CreateVersion7(occurredAt);
        ClientId = clientId;
        DocumentId = documentId;
        Version = version;
        Event = @event;
        FromStatus = fromStatus;
        ToStatus = toStatus;
        ActorType = actor.Type;
        ActorId = actor.Type == Domain.Actors.ActorType.System ? null : actor.Id;
        OccurredAt = occurredAt;
        FailureReason = failureReason;
        SignerId = signerId;
    }

    public Guid Id { get; private set; }

    public Guid ClientId { get; private set; }

    public Guid DocumentId { get; private set; }

    /// <summary>
    /// The document's version right after the change: the entry's place in the document's history, unique per
    /// document. Entries saved together share <see cref="OccurredAt"/>, so the history is ordered by this.
    /// </summary>
    public int Version { get; private set; }

    public HistoryEvent Event { get; private set; }

    public DocumentStatus? FromStatus { get; private set; }

    public DocumentStatus? ToStatus { get; private set; }

    public ActorType ActorType { get; private set; }

    /// <summary>Null for the system: the history does not tell the worker from the dispatcher.</summary>
    public Guid? ActorId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public FailureReason? FailureReason { get; private set; }

    /// <summary>The signer the entry is about, when it is about one.</summary>
    public Guid? SignerId { get; private set; }
}
