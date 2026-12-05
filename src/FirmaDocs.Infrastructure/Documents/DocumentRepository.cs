using FirmaDocs.Application.Documents;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Documents;

internal sealed class DocumentRepository(FirmaDocsDbContext dbContext) : IDocumentRepository
{
    // The aggregate is always loaded with all its signers (ADR 0010).
    public Task<Document?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Documents
            .Include(document => document.Signers)
            .SingleOrDefaultAsync(document => document.Id == id, cancellationToken);

    public Task<Document?> FindBySignerAsync(Guid signerId, CancellationToken cancellationToken) =>
        dbContext.Documents
            .Include(document => document.Signers)
            .SingleOrDefaultAsync(document => document.Signers.Any(signer => signer.Id == signerId), cancellationToken);

    // Support works on every client's documents, deleted ones included (ADR 0008, first case).
    public Task<Document?> FindForSupportAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Documents
            .IgnoreQueryFilters([FirmaDocsDbContext.TenantFilter, FirmaDocsDbContext.DeletedFilter])
            .Include(document => document.Signers)
            .SingleOrDefaultAsync(document => document.Id == id, cancellationToken);

    public void Add(Document document) => dbContext.Documents.Add(document);
}
