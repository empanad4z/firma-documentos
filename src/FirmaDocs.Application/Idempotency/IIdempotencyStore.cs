namespace FirmaDocs.Application.Idempotency;

/// <summary>Idempotency keys of the requests that create something, per client.</summary>
public interface IIdempotencyStore
{
    /// <summary>Reads what is already saved, ignoring the changes of the current operation.</summary>
    Task<IdempotencyRecord?> FindAsync(Guid clientId, Guid key, CancellationToken cancellationToken);

    /// <summary>Adds the key to the current operation; <see cref="Persistence.IUnitOfWork"/> saves it.</summary>
    void Add(IdempotencyRecord record);

    /// <returns>How many were removed.</returns>
    Task<int> DeleteExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken);
}
