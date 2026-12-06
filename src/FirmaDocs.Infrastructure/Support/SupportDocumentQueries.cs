using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Listing;
using FirmaDocs.Application.Support;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Infrastructure.Documents;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Support;

/// <summary>
/// Support's reads, over every client and including deleted documents: the first of the three cases where the tenant
/// filter is skipped, behind the Support policy of the /support routes (ADR 0008).
/// </summary>
internal sealed class SupportDocumentQueries(FirmaDocsDbContext dbContext) : ISupportDocumentQueries
{
    private IQueryable<Document> Documents =>
        dbContext.Documents.IgnoreQueryFilters([FirmaDocsDbContext.TenantFilter, FirmaDocsDbContext.DeletedFilter]);

    public async Task<SupportDocumentView?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var history = dbContext.DocumentHistory.IgnoreQueryFilters([FirmaDocsDbContext.TenantFilter]);
        var detail = await DocumentReads.GetDetailAsync(Documents, history, id, cancellationToken);
        return detail is null ? null : new SupportDocumentView(detail.View, detail.ClientId, detail.DeletedAt);
    }

    public Task<Page<SupportDocumentSummary>> ListAsync(DocumentListQuery query, Guid? clientId, CancellationToken cancellationToken)
    {
        var documents = clientId is { } client ? Documents.Where(document => document.ClientId == client) : Documents;
        return DocumentReads.ListAsync(
            documents,
            query,
            row => new SupportDocumentSummary(row.Summary, row.ClientId, row.DeletedAt),
            cancellationToken);
    }
}
