using FirmaDocs.Application.Persistence;

namespace FirmaDocs.Application.Jobs;

/// <summary>
/// The dispatcher's outbox relay (ADR 0004): takes the jobs that are due, publishes them in the Redis queue and marks
/// them sent, in one transaction that keeps the rows locked, so two dispatchers never publish the same row. Redis
/// writes each message to disk before answering, so only what is already stored is marked sent (ADR 0006).
/// </summary>
public sealed class PublishPendingJobs(IOutbox outbox, IJobQueue queue, IUnitOfWork unitOfWork, TimeProvider time)
{
    public const int BatchSize = 100;

    /// <returns>How many jobs were published.</returns>
    public async Task<int> ExecuteAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        var now = time.GetUtcNow();

        // If publishing fails halfway, the transaction rolls back and the published jobs are published again later;
        // the queue discards the repeated ones (ADR 0005).
        var jobs = await outbox.LockDueJobsAsync(now, BatchSize, cancellationToken);
        foreach (var job in jobs)
        {
            await queue.PublishAsync(JobMessage.From(job), cancellationToken);
            job.MarkSent(now);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return jobs.Count;
    }
}
