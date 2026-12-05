using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Persistence;
using FirmaDocs.Application.Signing;
using FirmaDocs.Application.Tenancy;

namespace FirmaDocs.Application.Jobs;

/// <summary>
/// Runs a job taken from the queue and marks it completed in the same transaction as its result (ADR 0005).
/// The caller sets the message's client as the current one before, so the tenant filter applies (ADR 0008).
/// </summary>
public sealed class ProcessJob(
    IOutbox outbox,
    PrepareDocument prepareDocument,
    ApplySignature applySignature,
    IUnitOfWork unitOfWork,
    ICurrentTenant tenant,
    TimeProvider time)
{
    public Task<JobOutcome> ExecuteAsync(JobMessage message, CancellationToken cancellationToken) =>
        RunAsync(message, giveUp: false, cancellationToken);

    /// <summary>The message was delivered too many times: record the failure on the document instead of running it.</summary>
    public Task<JobOutcome> GiveUpAsync(JobMessage message, CancellationToken cancellationToken) =>
        RunAsync(message, giveUp: true, cancellationToken);

    private async Task<JobOutcome> RunAsync(JobMessage message, bool giveUp, CancellationToken cancellationToken)
    {
        if (tenant.ClientId != message.ClientId)
        {
            throw new InvalidOperationException("The current client must be the message's client.");
        }

        // A message is processed only while its job is not completed and has the same attempt: a repeated message,
        // or one from an attempt that was already rescheduled, is skipped (ADR 0005).
        //
        // ADR 0005 says "still sent", but PENDING is accepted too. The dispatcher marks the job SENT in the same
        // transaction that publishes it, so a fast worker can read the message before that commit and still see
        // PENDING; and if that transaction rolls back after publishing, the job stays PENDING. Skipping it there
        // would acknowledge the only message, and the queue would discard the republication as a repeat, leaving
        // the document RECEIVED for good. Saving the completion waits for the dispatcher's lock on the row, so
        // COMPLETED is what remains.
        var job = await outbox.FindAsync(message.JobId, cancellationToken);
        if (job is not { Status: OutboxStatus.Pending or OutboxStatus.Sent } || job.Attempt != message.Attempt || job.ClientId != message.ClientId)
        {
            return JobOutcome.Skipped;
        }

        switch (job.Type)
        {
            case JobTypes.PrepareDocument when giveUp:
                await prepareDocument.GiveUpAsync(job.DocumentId, cancellationToken);
                break;
            case JobTypes.PrepareDocument:
                await prepareDocument.ExecuteAsync(job.DocumentId, cancellationToken);
                break;
            case JobTypes.ApplySignature when giveUp:
                await applySignature.GiveUpAsync(job, cancellationToken);
                break;
            case JobTypes.ApplySignature:
                // Saves its own result: the provider is called once, and a conflict repeats only the save (ADR 0013).
                return await applySignature.ExecuteAsync(job, cancellationToken);
            default:
                throw new NotSupportedException($"Unknown job type '{job.Type}'.");
        }

        job.Complete(time.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return giveUp ? JobOutcome.GivenUp : JobOutcome.Completed;
    }
}

public enum JobOutcome
{
    Completed,
    GivenUp,

    /// <summary>A transient failure: the job waits in the outbox for its next attempt (ADR 0005).</summary>
    Rescheduled,

    /// <summary>The job was already done or belongs to another attempt; the message can be acknowledged.</summary>
    Skipped,
}
