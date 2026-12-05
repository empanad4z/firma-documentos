namespace FirmaDocs.Infrastructure.Persistence;

/// <summary>Bound from the "ConnectionStrings" section, e.g. the ConnectionStrings__Postgres environment variable.</summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "ConnectionStrings";

    public string Postgres { get; set; } = string.Empty;
}
