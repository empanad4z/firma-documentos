namespace FirmaDocs.Application.Jobs;

/// <summary>Jobs saved in the outbox (ADR 0004).</summary>
public interface IOutbox
{
    Task<OutboxMessage?> FindAsync(Guid jobId, CancellationToken cancellationToken);

    /// <summary>
    /// Pending jobs that are due, oldest first, locked until the current transaction ends. Rows another dispatcher
    /// holds are skipped, not waited for (ADR 0004).
    /// </summary>
    Task<IReadOnlyList<OutboxMessage>> LockDueAsync(DateTimeOffset now, int count, CancellationToken cancellationToken);

    /// <returns>How many were removed.</returns>
    Task<int> DeleteCompletedBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken);
}
