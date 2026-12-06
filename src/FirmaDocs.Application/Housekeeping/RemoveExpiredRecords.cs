using FirmaDocs.Application.Idempotency;
using FirmaDocs.Application.Jobs;

namespace FirmaDocs.Application.Housekeeping;

/// <summary>
/// Keeps the outbox and the idempotency keys bounded: completed jobs and notices are removed after a day (ADR 0004),
/// failed notices after a week, and keys once they expire (ADR 0015). Keys answer until removed, so the 24-hour
/// guarantee is "at least".
/// </summary>
public sealed class RemoveExpiredRecords(IOutbox outbox, IIdempotencyStore idempotencyKeys, TimeProvider time)
{
    /// <summary>Completed jobs and notices stay this long, to follow what happened to a recent document.</summary>
    public static readonly TimeSpan CompletedJobRetention = TimeSpan.FromDays(1);

    /// <summary>Failed notices stay longer, to look into why a client's URL did not answer.</summary>
    public static readonly TimeSpan FailedNoticeRetention = TimeSpan.FromDays(7);

    public async Task<(int Completed, int FailedNotices, int IdempotencyKeys)> ExecuteAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var completed = await outbox.DeleteCompletedBeforeAsync(now - CompletedJobRetention, cancellationToken);
        var failedNotices = await outbox.DeleteFailedBeforeAsync(now - FailedNoticeRetention, cancellationToken);
        var keys = await idempotencyKeys.DeleteExpiredAsync(now, cancellationToken);
        return (completed, failedNotices, keys);
    }
}
