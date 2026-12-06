using FirmaDocs.Application.Batches;
using FirmaDocs.Domain.Batches;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Batches;

/// <summary>
/// The dispatcher looks for finished batches across every client, as it does for expired documents (ADR 0025, ADR
/// 0008). It only finds them; each one is then finished with its client as the current one. The deleted documents stay
/// hidden: they were in a final state, so they are settled anyway.
/// </summary>
internal sealed class FinishedBatches(FirmaDocsDbContext dbContext) : IFinishedBatches
{
    public async Task<IReadOnlyList<FinishedBatch>> FindDueAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken)
    {
        var settled = BatchProgress.IsSettled(now);
        var documents = dbContext.Documents.IgnoreQueryFilters([FirmaDocsDbContext.TenantFilter]);

        return await dbContext.Batches
            .IgnoreQueryFilters([FirmaDocsDbContext.TenantFilter])
            .AsNoTracking()
            .Where(batch => batch.FinishedAt == null)
            .Where(batch => documents.Where(document => document.BatchId == batch.Id).All(settled))
            .OrderBy(batch => batch.CreatedAt)
            .ThenBy(batch => batch.Id)
            .Take(limit)
            .Select(batch => new FinishedBatch(batch.Id, batch.ClientId))
            .ToListAsync(cancellationToken);
    }
}
