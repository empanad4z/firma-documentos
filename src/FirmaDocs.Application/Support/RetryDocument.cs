using FirmaDocs.Application.Actors;
using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Persistence;

namespace FirmaDocs.Application.Support;

/// <summary>
/// Support retries a document that FAILED for a platform cause, before its date (docs/estados.md, note 4). The change
/// creates new jobs in the outbox, in the same transaction (ADR 0004, ADR 0005).
/// </summary>
public sealed class RetryDocument(IDocumentRepository documents, IUnitOfWork unitOfWork, ICurrentActor currentActor, TimeProvider time)
{
    /// <returns>False when the document does not exist.</returns>
    /// <exception cref="Domain.DomainException">The document is not FAILED, its cause is not retryable, or its date passed (409).</exception>
    public async Task<bool> ExecuteAsync(Guid documentId, CancellationToken cancellationToken)
    {
        var support = currentActor.RequireSupport();
        var document = await documents.FindForSupportAsync(documentId, cancellationToken);
        if (document is null)
        {
            return false;
        }

        document.Retry(support, time.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}
