namespace FirmaDocs.Infrastructure.Webhooks;

/// <summary>Settings of the notice sender, under "Webhooks" (environment variables Webhooks__*).</summary>
public sealed class WebhookOptions
{
    public const string SectionName = "Webhooks";

    /// <summary>
    /// Turns off the rejection of destinations in internal networks (ADR 0022). Only the demo compose sets it, because
    /// its notice receiver is in the compose's network; off by default.
    /// </summary>
    public bool AllowPrivateNetworks { get; set; }
}

/// <param name="Timeout">
/// From resolving the name until the answer's headers arrive (ADR 0020). Fixed at 15 s; the tests shorten it.
/// </param>
public sealed record WebhookSenderSettings(TimeSpan Timeout)
{
    public static readonly WebhookSenderSettings Default = new(TimeSpan.FromSeconds(15));

    public TimeSpan Timeout { get; } = Timeout > TimeSpan.Zero
        ? Timeout
        : throw new ArgumentOutOfRangeException(nameof(Timeout), "A notice needs some time.");
}
