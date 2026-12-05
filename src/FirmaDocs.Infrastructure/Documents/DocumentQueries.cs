using System.Text.Json;
using FirmaDocs.Application.Documents;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Documents;

internal sealed class DocumentQueries(FirmaDocsDbContext dbContext) : IDocumentQueries
{
    public async Task<DocumentView?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        // The tenant filter applies: another client's document is not found, like a missing one (ADR 0008).
        var document = await dbContext.Documents
            .AsNoTracking()
            .Where(document => document.Id == id)
            .Select(document => new
            {
                document.Id,
                document.Title,
                document.Description,
                document.DocumentType,
                document.Metadata,
                document.SigningOrder,
                document.ExpiresAt,
                document.Status,
                document.FailureReason,
                document.CreatedAt,
                document.UpdatedAt,
                Signers = document.Signers
                    .OrderBy(signer => signer.Position)
                    .Select(signer => new
                    {
                        signer.Id,
                        signer.Rut,
                        signer.Name,
                        signer.Email,
                        signer.Position,
                        signer.Status,
                        signer.TokenExpiresAt,
                        signer.SignedAt,
                        signer.SignatureReceipt,
                        signer.RejectionReason,
                    })
                    .ToList(),
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (document is null)
        {
            return null;
        }

        var history = await dbContext.DocumentHistory
            .AsNoTracking()
            .Where(entry => entry.DocumentId == id)
            .OrderBy(entry => entry.OccurredAt)
            .ThenBy(entry => entry.Id)
            .Select(entry => new HistoryEntryView(
                entry.Event,
                entry.FromStatus,
                entry.ToStatus,
                entry.ActorType,
                entry.ActorId,
                entry.OccurredAt,
                entry.FailureReason,
                entry.SignerId))
            .ToListAsync(cancellationToken);

        return new DocumentView(
            document.Id,
            document.Title,
            document.Description,
            document.DocumentType,
            document.Metadata is null ? null : JsonSerializer.Deserialize<JsonElement>(document.Metadata),
            document.SigningOrder,
            document.ExpiresAt,
            document.Status,
            document.FailureReason,
            document.CreatedAt,
            document.UpdatedAt,
            [.. document.Signers.Select(signer => new SignerView(
                signer.Id,
                signer.Rut.ToString(),
                signer.Name,
                signer.Email.Value,
                signer.Position,
                signer.Status,
                signer.TokenExpiresAt,
                signer.SignedAt,
                signer.SignatureReceipt,
                signer.RejectionReason))],
            history);
    }
}
