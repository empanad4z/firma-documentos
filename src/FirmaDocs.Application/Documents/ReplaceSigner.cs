using FirmaDocs.Application.Actors;
using FirmaDocs.Application.Persistence;
using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Application.Documents;

/// <summary>
/// The client replaces a signer who has not signed yet (docs/estados.md, note 2). The new signer takes the replaced
/// one's position and state; the client then issues its token (ADR 0016).
/// </summary>
public sealed class ReplaceSigner(IDocumentRepository documents, IUnitOfWork unitOfWork, ICurrentActor currentActor, TimeProvider time)
{
    /// <returns>The new signer, or null when the document or the signer does not exist for this client (404, ADR 0008).</returns>
    /// <exception cref="Domain.DomainException">The signer cannot be replaced now, or the RUT is taken (409).</exception>
    public async Task<SignerView?> ExecuteAsync(Guid documentId, Guid signerId, NewSigner replacement, CancellationToken cancellationToken)
    {
        var client = currentActor.RequireClient();
        var document = await documents.FindAsync(documentId, cancellationToken);
        if (document?.FindSigner(signerId) is null)
        {
            return null;
        }

        var signer = document.ReplaceSigner(signerId, replacement, client, time.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return SignerView.Of(signer);
    }
}
