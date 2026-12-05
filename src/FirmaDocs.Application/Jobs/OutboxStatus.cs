namespace FirmaDocs.Application.Jobs;

/// <summary>Where an outbox message is in its life (ADR 0004).</summary>
public enum OutboxStatus
{
    /// <summary>Saved with the change that caused it; the dispatcher has not published it yet.</summary>
    Pending,

    /// <summary>Published in the Redis queue; a worker has not finished it yet.</summary>
    Sent,

    /// <summary>Done, or given up with the failure recorded on the document. Removed later.</summary>
    Completed,
}
