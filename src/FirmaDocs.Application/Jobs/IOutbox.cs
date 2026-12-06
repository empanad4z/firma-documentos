namespace FirmaDocs.Application.Jobs;

/// <summary>Jobs and notices saved in the outbox (ADR 0004).</summary>
public interface IOutbox
{
    Task<OutboxMessage?> FindAsync(Guid jobId, CancellationToken cancellationToken);

    /// <summary>
    /// Adds a message to the current operation; <see cref="Persistence.IUnitOfWork"/> saves it. A document's jobs and
    /// notices come from its events instead (ADR 0010).
    /// </summary>
    void Add(OutboxMessage message);

    /// <summary>
    /// Pending jobs that are due, oldest first, locked until the current transaction ends. Rows another dispatcher
    /// holds are skipped, not waited for (ADR 0004). Never notices: they do not go through Redis (ADR 0021).
    /// </summary>
    Task<IReadOnlyList<OutboxMessage>> LockDueJobsAsync(DateTimeOffset now, int count, CancellationToken cancellationToken);

    /// <summary>
    /// Pending notices that are due and that one notifier can send now (ADR 0021), oldest first, locked until the
    /// current transaction ends. Takes up to <paramref name="count"/>, and of each client only as many as keep its
    /// sends in progress within <paramref name="perClient"/>: when the first ones belong to a client at its limit, it
    /// takes the next ones of other clients. Rows another notifier holds are skipped.
    /// </summary>
    /// <param name="sendingByClient">This notifier's sends in progress, by client.</param>
    Task<IReadOnlyList<OutboxMessage>> LockDueNoticesAsync(
        DateTimeOffset now,
        int count,
        IReadOnlyDictionary<Guid, int> sendingByClient,
        int perClient,
        CancellationToken cancellationToken);

    /// <returns>How many were removed.</returns>
    Task<int> DeleteCompletedBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken);

    /// <summary>Removes the notices that failed before <paramref name="cutoff"/>.</summary>
    /// <returns>How many were removed.</returns>
    Task<int> DeleteFailedBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken);
}
