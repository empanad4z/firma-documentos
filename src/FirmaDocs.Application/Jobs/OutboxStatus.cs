namespace FirmaDocs.Application.Jobs;

/// <summary>Where an outbox message is in its life (ADR 0004).</summary>
public enum OutboxStatus
{
    /// <summary>
    /// Saved with the change that caused it: the dispatcher has not published the job yet, or the notice waits for
    /// its next attempt, reserved or not (ADR 0021).
    /// </summary>
    Pending,

    /// <summary>Published in the Redis queue; a worker has not finished it yet. Jobs only.</summary>
    Sent,

    /// <summary>
    /// Done: a job finished or given up with the failure recorded on the document, or a notice delivered or discarded
    /// because its client has no URL. Removed later.
    /// </summary>
    Completed,

    /// <summary>
    /// A notice that ran out of attempts or whose destination is in an internal network (ADR 0020, ADR 0022). Kept a
    /// while longer than the completed ones, to look into it, and then removed.
    /// </summary>
    Failed,
}
