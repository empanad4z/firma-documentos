using System.Text.Json;
using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Listing;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Documents;

/// <summary>
/// Projections shared by the client's and support's queries. Each caller decides which query filters apply to the
/// documents it passes (ADR 0008); this class never skips them.
/// </summary>
internal static class DocumentReads
{
    /// <summary>The detail of a document, with its signers and history, or null.</summary>
    public static async Task<DocumentDetail?> GetDetailAsync(
        IQueryable<Document> documents,
        IQueryable<DocumentHistoryEntry> history,
        Guid id,
        CancellationToken cancellationToken)
    {
        var document = await documents
            .AsNoTracking()
            .Where(document => document.Id == id)
            .Select(document => new
            {
                document.Id,
                document.ClientId,
                document.Title,
                document.Description,
                document.DocumentType,
                document.Metadata,
                document.SigningOrder,
                document.TemplateId,
                document.BatchId,
                document.ExpiresAt,
                document.Status,
                document.FailureReason,
                document.Version,
                document.CreatedAt,
                document.UpdatedAt,
                document.DeletedAt,
                Signers = document.Signers
                    .OrderBy(signer => signer.Position)
                    .ThenBy(signer => signer.Id)
                    .Select(signer => new
                    {
                        signer.Id,
                        signer.Rut,
                        signer.Name,
                        signer.Email,
                        signer.Role,
                        signer.Position,
                        signer.Status,
                        signer.TokenExpiresAt,
                        signer.SignedAt,
                        signer.SignatureReceipt,
                        signer.RejectionReason,
                        signer.ReplacedById,
                    })
                    .ToList(),
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (document is null)
        {
            return null;
        }

        var entries = await history
            .AsNoTracking()
            .Where(entry => entry.DocumentId == id)
            .OrderBy(entry => entry.Version)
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

        var view = new DocumentView(
            document.Id,
            document.Title,
            document.Description,
            document.DocumentType,
            document.Metadata is null ? null : JsonSerializer.Deserialize<JsonElement>(document.Metadata),
            document.SigningOrder,
            document.TemplateId,
            document.BatchId,
            document.ExpiresAt,
            document.Status,
            document.FailureReason,
            document.Version,
            document.CreatedAt,
            document.UpdatedAt,
            [.. document.Signers.Select(signer => new SignerView(
                signer.Id,
                signer.Rut.ToString(),
                signer.Name,
                signer.Email.Value,
                signer.Role,
                signer.Position,
                signer.Status,
                signer.TokenExpiresAt,
                signer.SignedAt,
                signer.SignatureReceipt,
                signer.RejectionReason,
                signer.ReplacedById))],
            entries);

        return new DocumentDetail(view, document.ClientId, document.DeletedAt);
    }

    /// <summary>
    /// A page of documents, newest first, after the cursor (ADR 0019). The total, when asked for, counts the same
    /// filters without the cursor.
    /// </summary>
    public static async Task<Page<T>> ListAsync<T>(
        IQueryable<Document> documents,
        DocumentListQuery query,
        Func<DocumentRow, T> toItem,
        CancellationToken cancellationToken)
    {
        var filtered = Filter(documents.AsNoTracking(), query);
        int? total = query.IncludeTotal ? await filtered.CountAsync(cancellationToken) : null;

        if (query.After is { } after)
        {
            // Row value comparison, which the (created_at, id) index answers directly: (created_at, id) < (@at, @id).
            filtered = filtered.Where(document =>
                EF.Functions.LessThan(
                    ValueTuple.Create(document.CreatedAt, document.Id),
                    ValueTuple.Create(after.CreatedAt, after.Id)));
        }

        // One more than the page, to know whether there is a next one.
        var rows = await filtered
            .OrderByDescending(document => document.CreatedAt)
            .ThenByDescending(document => document.Id)
            .Take(query.Limit + 1)
            .Select(document => new
            {
                document.Id,
                document.ClientId,
                document.Title,
                document.DocumentType,
                document.Status,
                document.FailureReason,
                document.SigningOrder,
                document.ExpiresAt,
                document.CreatedAt,
                document.UpdatedAt,
                document.DeletedAt,
                Signers = document.Signers
                    .Where(signer => signer.Status != SignerStatus.Replaced)
                    .OrderBy(signer => signer.Position)
                    .Select(signer => new { signer.Id, signer.Rut, signer.Name, signer.Email, signer.Role, signer.Position, signer.Status })
                    .ToList(),
            })
            .ToListAsync(cancellationToken);

        var items = rows
            .Take(query.Limit)
            .Select(row => new DocumentRow(
                new DocumentSummary(
                    row.Id,
                    row.Title,
                    row.DocumentType,
                    row.Status,
                    row.FailureReason,
                    row.SigningOrder,
                    row.ExpiresAt,
                    row.CreatedAt,
                    row.UpdatedAt,
                    [.. row.Signers.Select(signer => new SignerSummary(
                        signer.Id, signer.Rut.ToString(), signer.Name, signer.Email.Value, signer.Role, signer.Position, signer.Status))]),
                row.ClientId,
                row.DeletedAt))
            .ToList();

        var nextCursor = rows.Count > query.Limit ? new PageCursor(items[^1].Summary.CreatedAt, items[^1].Summary.Id).Encode() : null;
        return new Page<T>([.. items.Select(toItem)], nextCursor, total);
    }

    private static IQueryable<Document> Filter(IQueryable<Document> documents, DocumentListQuery query)
    {
        if (query.Statuses.Count > 0)
        {
            var statuses = query.Statuses;
            documents = documents.Where(document => statuses.Contains(document.Status));
        }

        if (query.CreatedFrom is { } from)
        {
            documents = documents.Where(document => document.CreatedAt >= from);
        }

        if (query.CreatedTo is { } to)
        {
            documents = documents.Where(document => document.CreatedAt < to);
        }

        // A replaced signer is no longer part of the flow, so it does not match.
        if (query.SignerRut is { } rut)
        {
            documents = documents.Where(document =>
                document.Signers.Any(signer => signer.Rut == rut && signer.Status != SignerStatus.Replaced));
        }

        if (query.BatchId is { } batchId)
        {
            documents = documents.Where(document => document.BatchId == batchId);
        }

        if (query.SignerEmail is { } email)
        {
            documents = documents.Where(document =>
                document.Signers.Any(signer => signer.Email == email && signer.Status != SignerStatus.Replaced));
        }

        return documents;
    }
}

internal sealed record DocumentDetail(DocumentView View, Guid ClientId, DateTimeOffset? DeletedAt);

internal sealed record DocumentRow(DocumentSummary Summary, Guid ClientId, DateTimeOffset? DeletedAt);
