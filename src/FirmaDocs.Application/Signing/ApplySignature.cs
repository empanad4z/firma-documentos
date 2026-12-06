using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Application.Persistence;
using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Application.Signing;

/// <summary>
/// The "signature.apply" job (ADR 0005, ADR 0013, ADR 0017). It calls the provider once, with a time limit and no
/// transaction open, and then saves the result together with the job's completion:
/// <list type="bullet">
/// <item>Signed: the signer is SIGNED; the signature that completes the document generates the signed copy first.</item>
/// <item>Transient failure with attempts left: the job is rescheduled in the outbox, with a growing wait.</item>
/// <item>Transient failure in the last attempt: the signer and the document are FAILED.</item>
/// </list>
/// If another operation saved the document first, the result is saved again on the current state, without calling
/// the provider again: every signature is over the original, which did not change (ADR 0013).
/// </summary>
public sealed class ApplySignature(
    IDocumentRepository documents,
    IOutbox outbox,
    IDocumentStorage storage,
    ISigningProvider provider,
    ISignedCopyGenerator signedCopies,
    IUnitOfWork unitOfWork,
    SigningSettings settings,
    TimeProvider time)
{
    /// <summary>Automatic attempts before the signature is FAILED (ADR 0005).</summary>
    public const int MaxAttempts = 5;

    /// <summary>
    /// Times the result is saved again after a concurrency conflict. After that the worker runs the whole job again and
    /// calls the provider again, with the same request id so a real provider can discard the repeat (ADR 0017).
    /// </summary>
    public const int MaxSaveAttempts = 3;

    /// <summary>Waits double after each failure: 30 s, 1, 2 and 4 min (ADR 0005).</summary>
    public static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(30);

    /// <summary>Up to 20 % more on each wait, so the jobs a provider outage failed together are not retried together.</summary>
    public const double MaxJitter = 0.2;

    /// <summary>The wait after the given attempt failed, without its random part.</summary>
    public static TimeSpan BaseRetryDelay(int failedAttempt) => FirstRetryDelay * Math.Pow(2, failedAttempt - 1);

    /// <param name="job">The job of the queue message, which <see cref="ProcessJob"/> found current.</param>
    public async Task<JobOutcome> ExecuteAsync(OutboxMessage job, CancellationToken cancellationToken)
    {
        var signerId = job.SignerId ?? throw new InvalidOperationException($"A {JobTypes.ApplySignature} job needs a signer.");
        var document = await documents.FindAsync(job.RequireDocumentId(), cancellationToken);
        if (document is null || !document.IsApplyingSignature(signerId))
        {
            return await DiscardAsync(job, cancellationToken);
        }

        var signer = document.FindSigner(signerId)!;
        var request = new SigningRequest(signer.Id, document.OriginalFile.Sha256, signer.Rut.ToString(), signer.Name);
        SignatureReceipt? receipt = null;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(settings.ProviderTimeout);
            receipt = await provider.SignAsync(request, limit.Token);
        }
        catch (SigningProviderUnavailableException)
        {
            // Handled below, with the rest of the transient failures.
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The provider took longer than the limit (ADR 0005).
        }

        for (var saveAttempt = 1; ; saveAttempt++)
        {
            try
            {
                return receipt is null
                    ? await ProviderFailedAsync(document, job, signerId, cancellationToken)
                    : await SaveSignatureAsync(document, job, signerId, receipt, cancellationToken);
            }
            catch (ConcurrencyConflictException) when (saveAttempt < MaxSaveAttempts)
            {
                unitOfWork.DiscardChanges();
                var attempt = job.Attempt;
                var current = await outbox.FindAsync(job.Id, cancellationToken);
                if (current is not { Status: OutboxStatus.Pending or OutboxStatus.Sent } || current.Attempt != attempt)
                {
                    return JobOutcome.Skipped;
                }

                job = current;
                document = await documents.FindAsync(job.RequireDocumentId(), cancellationToken);
                if (document is null || !document.IsApplyingSignature(signerId))
                {
                    // Rejected meanwhile: the signer is INTERRUPTED and the result is discarded (docs/estados.md).
                    return await DiscardAsync(job, cancellationToken);
                }
            }
        }
    }

    /// <summary>
    /// The message was delivered too many times: a platform failure, so the signature is FAILED with a reason support
    /// can retry (ADR 0005). <see cref="ProcessJob"/> completes the job.
    /// </summary>
    public async Task GiveUpAsync(OutboxMessage job, CancellationToken cancellationToken)
    {
        var signerId = job.SignerId ?? throw new InvalidOperationException($"A {JobTypes.ApplySignature} job needs a signer.");
        var document = await documents.FindAsync(job.RequireDocumentId(), cancellationToken);
        if (document is not null && document.IsApplyingSignature(signerId))
        {
            document.FailSignature(signerId, FailureReason.ProcessingError, Actor.System, time.GetUtcNow());
        }
    }

    private async Task<JobOutcome> SaveSignatureAsync(
        Document document, OutboxMessage job, Guid signerId, SignatureReceipt receipt, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var signedCopy = document.IsCompletedBy(signerId)
            ? await SaveSignedCopyAsync(document, signerId, receipt, now, cancellationToken)
            : null;

        document.ApplySignature(signerId, receipt, signedCopy, Actor.System, now);
        job.Complete(now);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return JobOutcome.Completed;
    }

    private async Task<JobOutcome> ProviderFailedAsync(Document document, OutboxMessage job, Guid signerId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (job.Attempt < MaxAttempts)
        {
            // The signer stays SIGNING while automatic attempts remain (docs/estados.md, "Firmante").
            var wait = BaseRetryDelay(job.Attempt) * (1 + (Random.Shared.NextDouble() * MaxJitter));
            job.Reschedule(now + wait);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return JobOutcome.Rescheduled;
        }

        document.FailSignature(signerId, FailureReason.SigningProviderUnavailable, Actor.System, now);
        job.Complete(now);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return JobOutcome.GivenUp;
    }

    /// <summary>
    /// The original with a signature page, written before the document refers to it (ADR 0013). If saving the document
    /// then fails, the file is an orphan, which nobody sees.
    /// </summary>
    private async Task<DocumentFile> SaveSignedCopyAsync(
        Document document, Guid signerId, SignatureReceipt receipt, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var page = new SignaturePage(
            document.Id,
            document.Title,
            document.OriginalFile.Sha256,
            now,
            [.. document.Signers
                .Where(signer => signer.Status == SignerStatus.Signed || signer.Id == signerId)
                .OrderBy(signer => signer.Position)
                .Select(signer => new SignaturePageSigner(
                    signer.Name,
                    signer.Rut.ToString(),
                    signer.SignedAt ?? now,
                    signer.Id == signerId ? receipt.Id : signer.SignatureReceipt!))]);

        await using var original = await storage.OpenReadAsync(document.ClientId, document.Id, document.OriginalFile.Id, cancellationToken);
        await using var copy = signedCopies.Generate(original, page);
        return await storage.SaveAsync(document.ClientId, document.Id, copy, cancellationToken);
    }

    // Nothing left to do: the signature was applied, rejected or cancelled meanwhile (ADR 0004).
    private async Task<JobOutcome> DiscardAsync(OutboxMessage job, CancellationToken cancellationToken)
    {
        job.Complete(time.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return JobOutcome.Completed;
    }
}
