namespace FirmaDocs.Worker;

/// <summary>How many jobs each worker replica runs at once (ADR 0026).</summary>
/// <param name="MaxConcurrentJobs">
/// Jobs in progress at once (Worker__MaxConcurrentJobs). A job spends most of its time waiting for the signing
/// provider, with no PostgreSQL connection open, so a higher value costs mostly the memory of the PDFs in progress.
/// </param>
public sealed record SigningJobConsumerSettings(int MaxConcurrentJobs)
{
    /// <summary>
    /// One replica alone takes 8 jobs, above the 6 signatures in progress of the peak hour, so the peak is covered while
    /// the other replica is down or restarting (ADR 0026).
    /// </summary>
    public const int DefaultMaxConcurrentJobs = 8;

    public static readonly SigningJobConsumerSettings Default = new(DefaultMaxConcurrentJobs);

    public int MaxConcurrentJobs { get; } = MaxConcurrentJobs >= 1
        ? MaxConcurrentJobs
        : throw new ArgumentOutOfRangeException(nameof(MaxConcurrentJobs), "Worker:MaxConcurrentJobs must be at least 1.");

    public static SigningJobConsumerSettings From(IConfiguration configuration) => new(
        configuration.GetValue<int?>("Worker:MaxConcurrentJobs") ?? DefaultMaxConcurrentJobs);
}
