using FirmaDocs.Application.Jobs;
using FirmaDocs.Application.Persistence;

namespace FirmaDocs.Application.Notices;

/// <summary>
/// The notifier's reservation (ADR 0021): in one short transaction, takes the due notices it can send now, counts an
/// attempt on each, moves its next attempt a minute ahead and commits. The sending happens afterwards, without a
/// transaction or a locked row while waiting for the client's answer.
/// </summary>
public sealed class ReserveDueNotices(IOutbox outbox, IUnitOfWork unitOfWork, TimeProvider time)
{
    /// <summary>More than the attempt's 15 s, so a reservation never ends while its notice is being sent (ADR 0021).</summary>
    public static readonly TimeSpan Reservation = TimeSpan.FromMinutes(1);

    /// <param name="count">The notifier's free sends.</param>
    /// <param name="sendingByClient">The notifier's sends in progress, by client.</param>
    /// <param name="perClient">The most sends in progress to one client.</param>
    /// <returns>The reserved notices, to send right away.</returns>
    public async Task<IReadOnlyList<ReservedNotice>> ExecuteAsync(
        int count, IReadOnlyDictionary<Guid, int> sendingByClient, int perClient, CancellationToken cancellationToken)
    {
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        var now = time.GetUtcNow();
        var due = await outbox.LockDueNoticesAsync(now, count, sendingByClient, perClient, cancellationToken);

        var reserved = new List<ReservedNotice>(due.Count);
        foreach (var notice in due)
        {
            // A notifier stopped during the last attempt, so its reservation ended without a result: that attempt
            // counted, and none is left.
            if (notice.Attempt >= NoticeSchedule.MaxAttempts)
            {
                notice.GiveUp(now, NoticeErrors.AttemptsExhausted);
                continue;
            }

            notice.Reserve(now, now + Reservation);
            reserved.Add(new ReservedNotice(notice.Id, notice.ClientId, notice.Attempt));
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return reserved;
    }
}

/// <param name="Attempt">The attempt this reservation is for: only it records the result.</param>
public sealed record ReservedNotice(Guid Id, Guid ClientId, int Attempt);
