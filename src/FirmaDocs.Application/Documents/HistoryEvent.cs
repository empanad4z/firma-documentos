namespace FirmaDocs.Application.Documents;

/// <summary>What a history entry records. Each domain event has its own.</summary>
public enum HistoryEvent
{
    DocumentReceived,
    DocumentPrepared,
    DocumentFailed,
    SignerTokenIssued,
    SignatureRequested,
    SignatureApplied,
    SignatureFailed,
    DocumentCompleted,
    DocumentRejected,
    DocumentCancelled,
    DocumentDeleted,
    DocumentUpdated,
    SignerReplaced,
    DocumentExpired,
    DocumentRetried,
}
