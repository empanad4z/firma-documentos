using FirmaDocs.Application.Idempotency;
using FirmaDocs.Application.Persistence;
using FirmaDocs.Infrastructure.Idempotency;
using Microsoft.EntityFrameworkCore;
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
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: IdempotencyRecordConfiguration.PrimaryKeyName,
        })
        {
            throw new IdempotencyKeyTakenException(exception);
        }
    }
}
