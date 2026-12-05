namespace FirmaDocs.Application.Persistence;

/// <summary>
/// Saves every change of the current operation in one transaction: the aggregates, their history and outbox messages
/// (ADR 0004, ADR 0010) and, when the request carries one, its idempotency key.
/// </summary>
public interface IUnitOfWork
{
    /// <exception cref="Idempotency.IdempotencyKeyTakenException">Another request saved the same idempotency key first.</exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
