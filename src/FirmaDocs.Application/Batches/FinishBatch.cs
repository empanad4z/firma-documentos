using FirmaDocs.Application.Jobs;
using FirmaDocs.Application.Notices;
using FirmaDocs.Application.Persistence;
using FirmaDocs.Domain.Batches;

namespace FirmaDocs.Application.Batches;

/// <summary>
/// The periodic check records that a batch finished, with its batch.finished notice in the same transaction (ADR 0025,
/// ADR 0004). The caller found it with <see cref="IFinishedBatches"/> and set its client as the current one, so the
/// tenant filter applies (ADR 0008).
/// </summary>
public sealed class FinishBatch(
    IBatchRepository batches, IBatchQueries queries, IOutbox outbox, IUnitOfWork unitOfWork, TimeProvider time)
{
    /// <returns>False when the batch was not found, already finished or still has an unsettled document.</returns>
    /// <exception cref="ConcurrencyConflictException">Another dispatcher finished the batch first.</exception>
    public async Task<bool> ExecuteAsync(Guid batchId, CancellationToken cancellationToken)
    {
        var batch = await batches.FindAsync(batchId, cancellationToken);
        var progress = await queries.GetAsync(batchId, cancellationToken);
        if (batch is null || progress is null || batch.FinishedAt is not null || progress.Status != BatchStatus.Finished)
        {
            return false;
        }

        var now = time.GetUtcNow();
        batch.Finish(now);
        outbox.Add(OutboxMessage.BatchNotice(
            NoticeTypes.BatchFinished,
            batch.ClientId,
            batch.Id,
            NoticePayload.BatchFinished(batch.Id, progress.DocumentCount, progress.StatusCounts, progress.DeletedCount, now),
            traceId: null,
            now));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}

/// <summary>Finds the batches the periodic check must finish, across every client (ADR 0025, ADR 0008).</summary>
public interface IFinishedBatches
{
    /// <summary>Batches not yet finished whose documents are all settled, oldest first.</summary>
    Task<IReadOnlyList<FinishedBatch>> FindDueAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken);
}

public sealed record FinishedBatch(Guid BatchId, Guid ClientId);
