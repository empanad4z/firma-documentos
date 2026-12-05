namespace FirmaDocs.Domain.Documents;

/// <summary>Codes of the <see cref="DomainException"/> thrown by the document aggregate.</summary>
public static class DocumentErrorCodes
{
    /// <summary>The operation is not allowed in the document's current state.</summary>
    public const string InvalidState = "INVALID_DOCUMENT_STATE";

    /// <summary>The operation is not allowed in the signer's current state.</summary>
    public const string InvalidSignerState = "INVALID_SIGNER_STATE";

    /// <summary>The document's expiration date passed: nothing new can start (docs/estados.md, "Vencimiento").</summary>
    public const string DocumentExpired = "DOCUMENT_EXPIRED";
}
