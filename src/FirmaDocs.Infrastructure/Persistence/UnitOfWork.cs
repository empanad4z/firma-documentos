using FirmaDocs.Application.Idempotency;
using FirmaDocs.Application.Persistence;
using FirmaDocs.Infrastructure.Documents;
using FirmaDocs.Infrastructure.Idempotency;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace FirmaDocs.Infrastructure.Persistence;

internal sealed class UnitOfWork(FirmaDocsDbContext dbContext) : IUnitOfWork
{
    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            // The Version column of the document changed since it was read (ADR 0010).
            throw new ConcurrencyConflictException(exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: DocumentHistoryEntryConfiguration.VersionIndexName,
        })
        {
            // The same conflict, found first by the history: EF Core inserts the new entries before it updates the
            // document, so when another operation saved this version first, the history's unique version fails before
            // the Version check does (ADR 0010).
            throw new ConcurrencyConflictException(exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: IdempotencyRecordConfiguration.PrimaryKeyName,
        })
        {
            throw new IdempotencyKeyTakenException(exception);
        }
    }

    public void DiscardChanges() => dbContext.ChangeTracker.Clear();

    public async Task<ITransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
        new Transaction(await dbContext.Database.BeginTransactionAsync(cancellationToken));

    private sealed class Transaction(IDbContextTransaction transaction) : ITransaction
    {
        public Task CommitAsync(CancellationToken cancellationToken) => transaction.CommitAsync(cancellationToken);

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
