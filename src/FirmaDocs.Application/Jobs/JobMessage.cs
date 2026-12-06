namespace FirmaDocs.Application.Jobs;

/// <summary>
/// What a queue message carries: only identifiers. The worker reads the current state from PostgreSQL (ADR 0005).
/// </summary>
/// <param name="FormatVersion">Lets a worker recognize messages written by a newer or older version.</param>
/// <param name="SignerId">The signer of a "signature.apply" job. Optional, so version 1 messages without it still read.</param>
public sealed record JobMessage(
    string Type,
    int FormatVersion,
    Guid JobId,
    int Attempt,
    Guid DocumentId,
    Guid ClientId,
    string? TraceId,
    Guid? SignerId = null)
{
    public const int CurrentFormatVersion = 1;

    public static JobMessage From(OutboxMessage job) =>
        new(job.Type, CurrentFormatVersion, job.Id, job.Attempt, job.RequireDocumentId(), job.ClientId, job.TraceId, job.SignerId);
}
