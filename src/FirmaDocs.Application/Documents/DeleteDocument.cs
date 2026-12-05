using FirmaDocs.Application.Actors;
using FirmaDocs.Application.Persistence;

namespace FirmaDocs.Application.Documents;

/// <summary>
/// The client deletes a finished document: a soft delete that hides it from the client and keeps its state, history
/// and PDFs, which support still sees (ADR 0008, docs/estados.md).
/// </summary>
public sealed class DeleteDocument(IDocumentRepository documents, IUnitOfWork unitOfWork, ICurrentActor currentActor, TimeProvider time)
{
    /// <returns>False when the document does not exist for this client, or is already deleted (404, ADR 0008).</returns>
    /// <exception cref="Domain.DomainException">The document is still in progress (409).</exception>
    public async Task<bool> ExecuteAsync(Guid documentId, CancellationToken cancellationToken)
    {
        var client = currentActor.RequireClient();
        var document = await documents.FindAsync(documentId, cancellationToken);
        if (document is null)
        {
            return false;
        }

        document.Delete(client, time.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}
