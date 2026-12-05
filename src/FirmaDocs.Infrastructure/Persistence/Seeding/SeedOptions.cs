namespace FirmaDocs.Infrastructure.Persistence.Seeding;

/// <summary>
/// Bound from the "Seed" section, e.g. Seed__Enabled and Seed__ApiKeys__ClientA (ADR 0007, ADR 0012).
/// The demo keys come only from the environment; the database stores their hashes.
/// </summary>
public sealed class SeedOptions
{
    public const string SectionName = "Seed";

    public bool Enabled { get; set; }

    public DemoApiKeys ApiKeys { get; set; } = new();
}

public sealed class DemoApiKeys
{
    public string? ClientA { get; set; }

    public string? ClientB { get; set; }

    public string? Support1 { get; set; }

    public string? Support2 { get; set; }
}
