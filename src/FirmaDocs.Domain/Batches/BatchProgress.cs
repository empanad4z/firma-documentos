using System.Linq.Expressions;
using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Domain.Batches;

/// <summary>
/// How far a batch went, from its documents (ADR 0025). A document is settled once nothing will change it without a
/// person deciding: in a final state, or FAILED and no longer retryable, for its reason or because its expiration date
/// passed. A settled document never goes back, so a finished batch never opens again.
/// </summary>
public static class BatchProgress
{
    /// <summary>
    /// The settled rule as an expression, so the database counts with it. It is <see cref="Document.IsFinal"/> and the
    /// negation of support's retry rule (<see cref="Document.IsRetryable"/> and the expiration date), written out
    /// because a query cannot call methods; the domain tests check that both agree in every state.
    /// </summary>
    public static Expression<Func<Document, bool>> IsSettled(DateTimeOffset now) =>
        document => document.Status == DocumentStatus.Completed
            || document.Status == DocumentStatus.Rejected
            || document.Status == DocumentStatus.Cancelled
            || document.Status == DocumentStatus.Expired
            || (document.Status == DocumentStatus.Failed
                && ((document.FailureReason != FailureReason.ProcessingError
                        && document.FailureReason != FailureReason.SigningProviderUnavailable)
                    || (document.ExpiresAt != null && document.ExpiresAt <= now)));

    /// <param name="unsettled">How many of the batch's documents are not settled.</param>
    public static BatchStatus StatusOf(int unsettled) => unsettled == 0 ? BatchStatus.Finished : BatchStatus.InProgress;
}
