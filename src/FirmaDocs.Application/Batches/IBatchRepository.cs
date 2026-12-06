using FirmaDocs.Domain.Batches;

namespace FirmaDocs.Application.Batches;

/// <summary>The client's batches, to add or finish them. The tenant filter finds only the client's own (ADR 0008).</summary>
public interface IBatchRepository
{
    Task<Batch?> FindAsync(Guid id, CancellationToken cancellationToken);

    void Add(Batch batch);
}
