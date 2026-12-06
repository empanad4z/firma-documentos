namespace FirmaDocs.Application.Notices;

/// <summary>Sends a notice to the client's URL, signed as Standard Webhooks says (ADR 0020).</summary>
public interface IWebhookSender
{
    /// <summary>
    /// One attempt: a 2xx within the time limit delivers it; any other answer, a redirect included, or a network error
    /// fails it. A destination in an internal network is rejected before connecting (ADR 0022).
    /// </summary>
    Task<NoticeDelivery> SendAsync(WebhookNotice notice, CancellationToken cancellationToken);
}

/// <param name="Id">The notice's ID, sent as webhook-id and the same on every attempt.</param>
/// <param name="Payload">The exact body to sign and send.</param>
public sealed record WebhookNotice(Uri Url, string Secret, Guid Id, string Payload);

/// <param name="Error">Why it failed, short and without the URL or the secret; null when delivered.</param>
public sealed record NoticeDelivery(NoticeDeliveryResult Result, string? Error)
{
    public static NoticeDelivery Delivered { get; } = new(NoticeDeliveryResult.Delivered, null);

    public static NoticeDelivery Failed(string error) => new(NoticeDeliveryResult.Failed, error);

    public static NoticeDelivery Rejected { get; } = new(NoticeDeliveryResult.Rejected, NoticeErrors.RejectedDestination);
}

public enum NoticeDeliveryResult
{
    Delivered,

    /// <summary>Retried on the schedule while attempts remain.</summary>
    Failed,

    /// <summary>The destination is in an internal network: retrying would not change it (ADR 0022).</summary>
    Rejected,
}

/// <summary>What a notice records as its last error, besides the failed attempts' own.</summary>
public static class NoticeErrors
{
    public const string NoWebhook = "NO_WEBHOOK";

    public const string RejectedDestination = "REJECTED_DESTINATION";

    public const string Timeout = "TIMEOUT";

    /// <summary>The notifier stopped during the last attempt and its reservation ended without a result.</summary>
    public const string AttemptsExhausted = "ATTEMPTS_EXHAUSTED";
}
