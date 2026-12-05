namespace FirmaDocs.Application.Jobs;

/// <summary>
/// The Redis queue of jobs (ADR 0005): each message goes to a single worker and stays pending, with its delivery count,
/// until that worker acknowledges it.
/// </summary>
public interface IJobQueue
{
    /// <summary>Creates the stream and the workers' group if missing. Safe to call from every process on startup.</summary>
    Task EnsureCreatedAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Sets how long the queue remembers published jobs to discard repeats. Only the publisher calls it: changing it
    /// clears what the queue remembers (ADR 0005).
    /// </summary>
    Task ConfigureDeduplicationAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Publishes a job. Publishing the same job and attempt again within the deduplication window adds nothing,
    /// so the dispatcher can publish again after a crash between publishing and marking (ADR 0005).
    /// </summary>
    Task PublishAsync(JobMessage message, CancellationToken cancellationToken);

    /// <summary>New messages for this consumer, up to <paramref name="count"/>.</summary>
    Task<IReadOnlyList<QueuedJob>> ReadAsync(string consumer, int count, CancellationToken cancellationToken);

    /// <summary>Takes over messages that another consumer left without activity for at least <paramref name="minIdle"/>.</summary>
    Task<IReadOnlyList<QueuedJob>> ClaimIdleAsync(string consumer, TimeSpan minIdle, int count, CancellationToken cancellationToken);

    /// <summary>Acknowledges the message and removes it from the stream.</summary>
    Task AcknowledgeAsync(string entryId, CancellationToken cancellationToken);
}

/// <param name="EntryId">The message's id in the stream, needed to acknowledge it.</param>
/// <param name="Message">Null when the message cannot be read, for example one written by an unknown format version.</param>
/// <param name="Deliveries">How many times the message has been delivered, this time included.</param>
public sealed record QueuedJob(string EntryId, JobMessage? Message, int Deliveries);
