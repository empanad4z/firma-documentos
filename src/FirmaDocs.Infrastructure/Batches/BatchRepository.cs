using FirmaDocs.Application.Batches;
using FirmaDocs.Domain.Batches;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Batches;

internal sealed class BatchRepository(FirmaDocsDbContext dbContext) : IBatchRepository
{
    public Task<Batch?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Batches.SingleOrDefaultAsync(batch => batch.Id == id, cancellationToken);

    public void Add(Batch batch) => dbContext.Batches.Add(batch);
}
