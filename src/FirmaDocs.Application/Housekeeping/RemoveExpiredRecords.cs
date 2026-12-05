using FirmaDocs.Application.Idempotency;
using FirmaDocs.Application.Jobs;

namespace FirmaDocs.Application.Housekeeping;

/// <summary>
/// Keeps the outbox and the idempotency keys bounded: completed jobs are removed after a day (ADR 0004), and keys once
/// they expire (ADR 0015). Keys answer until removed, so the 24-hour guarantee is "at least".
/// </summary>
public sealed class RemoveExpiredRecords(IOutbox outbox, IIdempotencyStore idempotencyKeys, TimeProvider time)
{
    /// <summary>Completed jobs stay this long, to follow what happened to a recent document.</summary>
    public static readonly TimeSpan CompletedJobRetention = TimeSpan.FromDays(1);

    public async Task<(int Jobs, int IdempotencyKeys)> ExecuteAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var jobs = await outbox.DeleteCompletedBeforeAsync(now - CompletedJobRetention, cancellationToken);
        var keys = await idempotencyKeys.DeleteExpiredAsync(now, cancellationToken);
        return (jobs, keys);
    }
}
