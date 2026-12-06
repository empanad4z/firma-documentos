using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Listing;
using FirmaDocs.Infrastructure.Persistence;

namespace FirmaDocs.Infrastructure.Documents;

/// <summary>
/// The client's reads. Both query filters apply: another client's document, or a deleted one, is not found, like a
/// missing one (ADR 0008).
/// </summary>
internal sealed class DocumentQueries(FirmaDocsDbContext dbContext) : IDocumentQueries
{
    public async Task<DocumentView?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        (await DocumentReads.GetDetailAsync(dbContext.Documents, dbContext.DocumentHistory, id, cancellationToken))?.View;

    public Task<Page<DocumentSummary>> ListAsync(DocumentListQuery query, CancellationToken cancellationToken) =>
        DocumentReads.ListAsync(dbContext.Documents, query, row => row.Summary, cancellationToken);
}
