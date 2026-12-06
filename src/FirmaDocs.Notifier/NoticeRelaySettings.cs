namespace FirmaDocs.Notifier;

/// <summary>How many notices each notifier replica sends at once (ADR 0021).</summary>
/// <param name="MaxConcurrency">Sends in progress at once (Webhooks__MaxConcurrency).</param>
/// <param name="MaxConcurrencyPerClient">
/// Of those, the most to a single client (Webhooks__MaxConcurrencyPerClient), so a client whose URL is slow leaves
/// the rest to the others.
/// </param>
public sealed record NoticeRelaySettings(int MaxConcurrency, int MaxConcurrencyPerClient)
{
    public const int DefaultMaxConcurrency = 8;

    public const int DefaultMaxConcurrencyPerClient = 2;

    public static readonly NoticeRelaySettings Default = new(DefaultMaxConcurrency, DefaultMaxConcurrencyPerClient);

    public int MaxConcurrency { get; } = MaxConcurrency >= 1
        ? MaxConcurrency
        : throw new ArgumentOutOfRangeException(nameof(MaxConcurrency), "Webhooks:MaxConcurrency must be at least 1.");

    public int MaxConcurrencyPerClient { get; } = MaxConcurrencyPerClient >= 1 && MaxConcurrencyPerClient <= MaxConcurrency
        ? MaxConcurrencyPerClient
        : throw new ArgumentOutOfRangeException(
            nameof(MaxConcurrencyPerClient), "Webhooks:MaxConcurrencyPerClient must be between 1 and Webhooks:MaxConcurrency.");

    public static NoticeRelaySettings From(IConfiguration configuration) => new(
        configuration.GetValue<int?>("Webhooks:MaxConcurrency") ?? DefaultMaxConcurrency,
        configuration.GetValue<int?>("Webhooks:MaxConcurrencyPerClient") ?? DefaultMaxConcurrencyPerClient);
}
