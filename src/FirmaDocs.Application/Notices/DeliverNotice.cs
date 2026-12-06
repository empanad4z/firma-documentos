using FirmaDocs.Application.Clients;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Application.Persistence;

namespace FirmaDocs.Application.Notices;

/// <summary>
/// One attempt of a reserved notice (ADR 0020): sends it to the URL the client has now and records the result. A
/// client without a URL discards it; a failure waits for the next attempt of the schedule, and the eighth one, or a
/// destination in an internal network (ADR 0022), leaves it failed.
/// </summary>
public sealed class DeliverNotice(
    IOutbox outbox,
    IClientQueries clients,
    IWebhookSender sender,
    IUnitOfWork unitOfWork,
    TimeProvider time)
{
    public async Task<NoticeOutcome> ExecuteAsync(ReservedNotice reserved, CancellationToken cancellationToken)
    {
        // Only the reservation of the current attempt records it, as the worker does with a job's (ADR 0018): if
        // another notifier took it after this reservation ended, the result is that one's.
        var notice = await outbox.FindAsync(reserved.Id, cancellationToken);
        if (notice is not { Kind: OutboxKind.Notice, Status: OutboxStatus.Pending } || notice.Attempt != reserved.Attempt)
        {
            return new NoticeOutcome(NoticeResult.Skipped, null);
        }

        var webhook = await clients.GetWebhookAsync(notice.ClientId, cancellationToken);
        if (webhook is null)
        {
            notice.Complete(time.GetUtcNow(), NoticeErrors.NoWebhook);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return new NoticeOutcome(NoticeResult.Discarded, NoticeErrors.NoWebhook);
        }

        var delivery = await sender.SendAsync(new WebhookNotice(webhook.Url, webhook.Secret, notice.Id, notice.Payload!), cancellationToken);
        var now = time.GetUtcNow();
        var outcome = delivery.Result switch
        {
            NoticeDeliveryResult.Delivered => Delivered(),
            NoticeDeliveryResult.Failed when notice.Attempt < NoticeSchedule.MaxAttempts => Retry(),
            _ => GiveUp(),
        };

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return outcome;

        NoticeOutcome Delivered()
        {
            notice.Complete(now, note: null);
            return new NoticeOutcome(NoticeResult.Delivered, null);
        }

        NoticeOutcome Retry()
        {
            notice.RetryAt(now + NoticeSchedule.Wait(notice.Attempt), delivery.Error!);
            return new NoticeOutcome(NoticeResult.Rescheduled, delivery.Error);
        }

        NoticeOutcome GiveUp()
        {
            notice.GiveUp(now, delivery.Error!);
            return new NoticeOutcome(NoticeResult.GivenUp, delivery.Error);
        }
    }
}

/// <param name="Error">Why it was not delivered, as the notice records it.</param>
public sealed record NoticeOutcome(NoticeResult Result, string? Error);

public enum NoticeResult
{
    Delivered,
    Rescheduled,
    GivenUp,

    /// <summary>The client has no URL.</summary>
    Discarded,

    /// <summary>Another reservation owns the notice now.</summary>
    Skipped,
}
