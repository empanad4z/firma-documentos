namespace FirmaDocs.Application.Jobs;

/// <summary>Jobs that go through the Redis queue (ADR 0005).</summary>
public static class JobTypes
{
    /// <summary>Validates the PDF of a received document and opens its flow.</summary>
    public const string PrepareDocument = "document.prepare";
}
