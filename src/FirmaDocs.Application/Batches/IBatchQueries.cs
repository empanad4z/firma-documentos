using FirmaDocs.Application.Listing;
using FirmaDocs.Domain.Batches;
using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Application.Batches;

/// <summary>
/// The client's reads of its batches, with their progress counted from their documents (ADR 0025); another client's
/// batch is not found (ADR 0008).
/// </summary>
public interface IBatchQueries
{
    Task<BatchView?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Newest first, paged by cursor (ADR 0019).</summary>
    Task<Page<BatchView>> ListAsync(BatchListQuery query, CancellationToken cancellationToken);
}

/// <param name="After">The last batch of the previous page; null for the first page.</param>
/// <param name="IncludeTotal">Also count the client's batches, with one more query.</param>
public sealed record BatchListQuery(PageCursor? After, int Limit, bool IncludeTotal);

/// <summary>A batch and how far it went (docs/estados.md, "Lote").</summary>
/// <param name="Status">FINISHED once every document is settled: in a final state, or FAILED and no longer retryable.</param>
/// <param name="DocumentCount">The documents created with the batch.</param>
/// <param name="InvalidCount">The documents of the request that were not created; their errors were in its answer.</param>
/// <param name="StatusCounts">How many of its documents are in each state, every state included.</param>
/// <param name="DeletedCount">Its documents the client deleted, which no longer show; they were already in a final state.</param>
public sealed record BatchView(
    Guid Id,
    BatchStatus Status,
    int DocumentCount,
    int InvalidCount,
    IReadOnlyDictionary<DocumentStatus, int> StatusCounts,
    int DeletedCount,
    DateTimeOffset CreatedAt)
{
    /// <param name="counts">How many of the batch's visible documents are in each state.</param>
    /// <param name="unsettled">How many of them are not settled yet.</param>
    public static BatchView Of(
        Guid id, int documentCount, int invalidCount, DateTimeOffset createdAt, IReadOnlyDictionary<DocumentStatus, int> counts, int unsettled)
    {
        var statusCounts = Enum.GetValues<DocumentStatus>().ToDictionary(status => status, status => counts.GetValueOrDefault(status));
        return new BatchView(
            id,
            BatchProgress.StatusOf(unsettled),
            documentCount,
            invalidCount,
            statusCounts,
            documentCount - statusCounts.Values.Sum(),
            createdAt);
    }
}
