using FirmaDocs.Application.Documents;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Documents;

/// <summary>
/// The dispatcher looks for expired documents across every client: the second of the three cases where the tenant
/// filter is skipped (ADR 0008). It only finds them; each one is then expired with its client as the current one.
/// </summary>
internal sealed class ExpiringDocuments(FirmaDocsDbContext dbContext) : IExpiringDocuments
{
    public async Task<IReadOnlyList<ExpiringDocument>> FindDueAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken) =>
        await dbContext.Documents
            .IgnoreQueryFilters([FirmaDocsDbContext.TenantFilter])
            .AsNoTracking()
            .Where(document => document.Status == DocumentStatus.Received || document.Status == DocumentStatus.InProgress)
            .Where(document => document.ExpiresAt != null && document.ExpiresAt <= now)
            // A signature in progress finishes first (docs/estados.md, "Vencimiento").
            .Where(document => !document.Signers.Any(signer => signer.Status == SignerStatus.Signing))
            .OrderBy(document => document.ExpiresAt)
            .ThenBy(document => document.Id)
            .Take(limit)
            .Select(document => new ExpiringDocument(document.Id, document.ClientId))
            .ToListAsync(cancellationToken);
}
