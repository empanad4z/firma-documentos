using FirmaDocs.Application.Actors;
using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Persistence;

namespace FirmaDocs.Application.Signing;

/// <summary>
/// The signer rejects with its token and a reason: the document is REJECTED at once, without going through the queue
/// (ADR 0005), and the signatures in progress are INTERRUPTED.
/// </summary>
public sealed class RejectDocument(IDocumentRepository documents, IUnitOfWork unitOfWork, ICurrentActor currentActor, TimeProvider time)
{
    /// <returns>False when the signer's document is not found (404).</returns>
    /// <exception cref="Domain.DomainException">The signer cannot reject now (409).</exception>
    public async Task<bool> ExecuteAsync(string reason, CancellationToken cancellationToken)
    {
        var signer = CurrentSigner.Require(currentActor);
        var document = await documents.FindBySignerAsync(signer.Id, cancellationToken);
        if (document is null)
        {
            return false;
        }

        document.Reject(signer.Id, reason.Trim(), signer, time.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}
