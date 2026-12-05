using FirmaDocs.Application.Persistence;
using FirmaDocs.Domain.Actors;

namespace FirmaDocs.Application.Documents;

/// <summary>
/// The periodic check expires a document past its date (docs/estados.md, "Vencimiento"). The caller found it with
/// <see cref="IExpiringDocuments"/> and set its client as the current one, so the tenant filter applies (ADR 0008).
/// </summary>
public sealed class ExpireDocument(IDocumentRepository documents, IUnitOfWork unitOfWork, TimeProvider time)
{
    /// <returns>
    /// False when the document can no longer expire: a signature started, or it was cancelled or expired meanwhile. The
    /// next check looks again.
    /// </returns>
    /// <exception cref="ConcurrencyConflictException">Another operation saved the document first.</exception>
    public async Task<bool> ExecuteAsync(Guid documentId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var document = await documents.FindAsync(documentId, cancellationToken);
        if (document is null || !document.CanExpire(now))
        {
            return false;
        }

        document.Expire(Actor.System, now);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}

/// <summary>Finds the documents the periodic check must expire, across every client (ADR 0008, second case).</summary>
public interface IExpiringDocuments
{
    /// <summary>
    /// Documents in RECEIVED or IN_PROGRESS whose date passed and with no signature in progress, oldest date first.
    /// </summary>
    Task<IReadOnlyList<ExpiringDocument>> FindDueAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken);
}

public sealed record ExpiringDocument(Guid DocumentId, Guid ClientId);
