namespace FirmaDocs.Application.Signing;

/// <summary>How the worker calls the signing provider (ADR 0005).</summary>
/// <param name="ProviderTimeout">
/// A call that takes longer counts as a transient failure, so a slow worker never keeps a message past the 60 s after
/// which another worker claims it.
/// </param>
public sealed record SigningSettings(TimeSpan ProviderTimeout)
{
    public static readonly SigningSettings Default = new(TimeSpan.FromSeconds(20));

    public TimeSpan ProviderTimeout { get; } = ProviderTimeout > TimeSpan.Zero
        ? ProviderTimeout
        : throw new ArgumentOutOfRangeException(nameof(ProviderTimeout), "The provider needs some time.");
}
