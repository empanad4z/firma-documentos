namespace FirmaDocs.Application.Documents;

/// <summary>How long a signer token works after it is issued (ADR 0016), set with SignerTokens__Lifetime.</summary>
public sealed record SignerTokenSettings(TimeSpan Lifetime)
{
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromDays(1);

    public TimeSpan Lifetime { get; } = Lifetime > TimeSpan.Zero
        ? Lifetime
        : throw new ArgumentOutOfRangeException(nameof(Lifetime), "A token must last some time.");
}
