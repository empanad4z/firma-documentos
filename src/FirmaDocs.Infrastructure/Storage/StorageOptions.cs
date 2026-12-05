namespace FirmaDocs.Infrastructure.Storage;

/// <summary>Bound from the "Storage" section, e.g. Storage__Root. The API and the worker mount the same volume there.</summary>
public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    public string Root { get; set; } = "/data/documents";
}
