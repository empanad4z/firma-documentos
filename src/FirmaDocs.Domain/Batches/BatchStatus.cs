namespace FirmaDocs.Domain.Batches;

/// <summary>States of a batch, counted from its documents when read (docs/estados.md, "Lote"; ADR 0025).</summary>
public enum BatchStatus
{
    /// <summary>Some document is not settled yet.</summary>
    InProgress,

    /// <summary>Every document is settled: in a final state, or FAILED and no longer retryable.</summary>
    Finished,
}
