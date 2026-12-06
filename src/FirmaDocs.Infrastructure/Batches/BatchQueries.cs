using FirmaDocs.Application.Batches;
using FirmaDocs.Application.Listing;
using FirmaDocs.Domain.Batches;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Batches;

/// <summary>
/// The client's reads of its batches, with their progress counted from their documents when read (ADR 0025). The
/// tenant filter hides other clients' batches and documents (ADR 0008), and the deleted documents stay hidden: the
/// view counts them apart.
/// </summary>
internal sealed class BatchQueries(FirmaDocsDbContext dbContext, TimeProvider time) : IBatchQueries
{
    public async Task<BatchView?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var batch = await dbContext.Batches
            .AsNoTracking()
            .Where(batch => batch.Id == id)
            .Select(batch => new BatchRow(batch.Id, batch.DocumentCount, batch.InvalidCount, batch.CreatedAt))
            .SingleOrDefaultAsync(cancellationToken);

        return batch is null ? null : (await WithProgressAsync([batch], cancellationToken))[0];
    }

    /// <summary>Newest first after the cursor, as the other listings (ADR 0019); the total ignores the cursor.</summary>
    public async Task<Page<BatchView>> ListAsync(BatchListQuery query, CancellationToken cancellationToken)
    {
        var batches = dbContext.Batches.AsNoTracking();
        int? total = query.IncludeTotal ? await batches.CountAsync(cancellationToken) : null;

        if (query.After is { } after)
        {
            // Row value comparison, which the (client_id, created_at, id) index answers directly.
            batches = batches.Where(batch =>
                EF.Functions.LessThan(ValueTuple.Create(batch.CreatedAt, batch.Id), ValueTuple.Create(after.CreatedAt, after.Id)));
        }

        // One more than the page, to know whether there is a next one.
        var rows = await batches
            .OrderByDescending(batch => batch.CreatedAt)
            .ThenByDescending(batch => batch.Id)
            .Take(query.Limit + 1)
            .Select(batch => new BatchRow(batch.Id, batch.DocumentCount, batch.InvalidCount, batch.CreatedAt))
            .ToListAsync(cancellationToken);

        var items = await WithProgressAsync([.. rows.Take(query.Limit)], cancellationToken);
        var nextCursor = rows.Count > query.Limit ? new PageCursor(items[^1].CreatedAt, items[^1].Id).Encode() : null;
        return new Page<BatchView>(items, nextCursor, total);
    }

    /// <summary>Counts the documents of every batch of the page at once: by state, and those already settled.</summary>
    private async Task<List<BatchView>> WithProgressAsync(IReadOnlyList<BatchRow> batches, CancellationToken cancellationToken)
    {
        if (batches.Count == 0)
        {
            return [];
        }

        Guid?[] ids = [.. batches.Select(batch => (Guid?)batch.Id)];
        var documents = dbContext.Documents.AsNoTracking().Where(document => ids.Contains(document.BatchId));

        var byStatus = await documents
            .GroupBy(document => new { document.BatchId, document.Status })
            .Select(group => new { group.Key.BatchId, group.Key.Status, Count = group.Count() })
            .ToListAsync(cancellationToken);

        var settled = await documents
            .Where(BatchProgress.IsSettled(time.GetUtcNow()))
            .GroupBy(document => document.BatchId)
            .Select(group => new { BatchId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.BatchId!.Value, group => group.Count, cancellationToken);

        return [.. batches.Select(batch =>
        {
            var counts = byStatus.Where(row => row.BatchId == batch.Id).ToDictionary(row => row.Status, row => row.Count);
            var unsettled = counts.Values.Sum() - settled.GetValueOrDefault(batch.Id);
            return BatchView.Of(batch.Id, batch.DocumentCount, batch.InvalidCount, batch.CreatedAt, counts, unsettled);
        })];
    }

    private sealed record BatchRow(Guid Id, int DocumentCount, int InvalidCount, DateTimeOffset CreatedAt);
}
