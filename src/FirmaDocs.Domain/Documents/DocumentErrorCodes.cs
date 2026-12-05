namespace FirmaDocs.Domain.Documents;

/// <summary>Codes of the <see cref="DomainException"/> thrown by the document aggregate.</summary>
public static class DocumentErrorCodes
{
    /// <summary>The operation is not allowed in the document's current state.</summary>
    public const string InvalidState = "INVALID_DOCUMENT_STATE";
}
