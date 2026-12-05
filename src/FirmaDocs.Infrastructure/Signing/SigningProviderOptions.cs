namespace FirmaDocs.Infrastructure.Signing;

/// <summary>The simulated provider's behavior, from SigningProvider__* (ADR 0017).</summary>
public sealed class SigningProviderOptions
{
    public const string SectionName = "SigningProvider";

    /// <summary>Shortest time a signature takes.</summary>
    public TimeSpan MinDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Longest time a signature takes.</summary>
    public TimeSpan MaxDelay { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Probability, from 0 to 1, that a call fails as if the provider were unavailable.</summary>
    public double FailureRate { get; set; }
}
