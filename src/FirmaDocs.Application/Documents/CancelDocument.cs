using FirmaDocs.Application.Actors;
using FirmaDocs.Application.Persistence;

namespace FirmaDocs.Application.Documents;

/// <summary>
/// The client cancels a document: the flow stops without going through the queue (ADR 0005), and the signatures in
/// progress are INTERRUPTED, so the worker discards them (docs/estados.md, "Casos límite").
/// </summary>
public sealed class CancelDocument(IDocumentRepository documents, IUnitOfWork unitOfWork, ICurrentActor currentActor, TimeProvider time)
{
    /// <returns>False when the document does not exist for this client (404, ADR 0008).</returns>
    /// <exception cref="Domain.DomainException">The document cannot be cancelled now (409).</exception>
    public async Task<bool> ExecuteAsync(Guid documentId, CancellationToken cancellationToken)
    {
        var client = currentActor.RequireClient();
        var document = await documents.FindAsync(documentId, cancellationToken);
        if (document is null)
        {
            return false;
        }

        document.Cancel(client, time.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}
