namespace FirmaDocs.Application.Notices;

/// <summary>The notices a client receives at its URL (ADR 0020).</summary>
public static class NoticeTypes
{
    /// <summary>A document changed state, in each change with a notice in docs/estados.md.</summary>
    public const string DocumentStatusChanged = "document.status_changed";

    /// <summary>A signer's signature was applied: in a flow in order, the next signer's turn comes.</summary>
    public const string SignatureApplied = "signature.applied";

    /// <summary>Every document of a batch is settled: in a final state, or FAILED and no longer retryable (ADR 0025).</summary>
    public const string BatchFinished = "batch.finished";
}
