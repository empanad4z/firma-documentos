using FirmaDocs.Application.Idempotency;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Idempotency;

internal sealed class IdempotencyStore(FirmaDocsDbContext dbContext) : IIdempotencyStore
{
    // Without tracking, so the record that the current operation is adding does not hide the one already saved.
    public Task<IdempotencyRecord?> FindAsync(Guid clientId, Guid key, CancellationToken cancellationToken) =>
        dbContext.IdempotencyKeys
            .AsNoTracking()
            .SingleOrDefaultAsync(record => record.ClientId == clientId && record.Key == key, cancellationToken);

    public void Add(IdempotencyRecord record) => dbContext.IdempotencyKeys.Add(record);

    public Task<int> DeleteExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        dbContext.IdempotencyKeys.Where(record => record.ExpiresAt <= now).ExecuteDeleteAsync(cancellationToken);
}
