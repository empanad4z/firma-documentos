namespace FirmaDocs.Domain.Documents;

/// <summary>
/// Why a document is in <see cref="DocumentStatus.Failed"/>. It separates a cause in the document itself,
/// which retrying cannot fix, from a cause in the platform, which support can retry (docs/estados.md).
/// </summary>
public enum FailureReason
{
    /// <summary>The PDF cannot be interpreted: any error while reading it, encryption or no pages (ADR 0014). Not retryable.</summary>
    PdfUnreadable,

    /// <summary>The platform failed while processing the document. Support can retry it.</summary>
    ProcessingError,

    /// <summary>The signing provider failed in every automatic attempt (ADR 0005, ADR 0017). Support can retry it.</summary>
    SigningProviderUnavailable,
}
