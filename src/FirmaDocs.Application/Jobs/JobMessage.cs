namespace FirmaDocs.Application.Jobs;

/// <summary>
/// What a queue message carries: only identifiers. The worker reads the current state from PostgreSQL (ADR 0005).
/// </summary>
/// <param name="FormatVersion">Lets a worker recognize messages written by a newer or older version.</param>
public sealed record JobMessage(
    string Type,
    int FormatVersion,
    Guid JobId,
    int Attempt,
    Guid DocumentId,
    Guid ClientId,
    string? TraceId)
{
    public const int CurrentFormatVersion = 1;

    public static JobMessage From(OutboxMessage job) =>
        new(job.Type, CurrentFormatVersion, job.Id, job.Attempt, job.DocumentId, job.ClientId, job.TraceId);
}
