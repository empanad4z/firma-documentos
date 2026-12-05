namespace FirmaDocs.Application.Persistence;

/// <summary>
/// Saves every change of the current operation in one transaction: the aggregates, their history and outbox messages
/// (ADR 0004, ADR 0010) and, when the request carries one, its idempotency key.
/// </summary>
public interface IUnitOfWork
{
    /// <exception cref="Idempotency.IdempotencyKeyTakenException">Another request saved the same idempotency key first.</exception>
    /// <exception cref="ConcurrencyConflictException">Another operation saved the same document first.</exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Forgets every loaded entity and unsaved change, so the operation can read the current state again after a
    /// <see cref="ConcurrencyConflictException"/>.
    /// </summary>
    void DiscardChanges();

    /// <summary>
    /// For an operation that must keep rows locked between reading and saving, such as publishing the outbox.
    /// Without <see cref="ITransaction.CommitAsync"/>, disposing it rolls everything back.
    /// </summary>
    Task<ITransaction> BeginTransactionAsync(CancellationToken cancellationToken);
}

public interface ITransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
}
