namespace FirmaDocs.Application.Jobs;

/// <summary>Jobs saved in the outbox (ADR 0004).</summary>
public interface IOutbox
{
    Task<OutboxMessage?> FindAsync(Guid jobId, CancellationToken cancellationToken);
}
