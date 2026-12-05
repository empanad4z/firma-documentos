using FirmaDocs.Application.Actors;
using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Persistence;

namespace FirmaDocs.Application.Signing;

/// <summary>
/// The signer signs with its token: PENDING to SIGNING. The answer does not wait for the provider: the
/// "signature.apply" job is saved with the change, and the worker applies it later (ADR 0004, ADR 0005).
/// </summary>
public sealed class SignDocument(IDocumentRepository documents, IUnitOfWork unitOfWork, ICurrentActor currentActor, TimeProvider time)
{
    /// <returns>False when the signer's document is not found (404).</returns>
    /// <exception cref="Domain.DomainException">The signer cannot sign now (409).</exception>
    public async Task<bool> ExecuteAsync(CancellationToken cancellationToken)
    {
        var signer = CurrentSigner.Require(currentActor);
        var document = await documents.FindBySignerAsync(signer.Id, cancellationToken);
        if (document is null)
        {
            return false;
        }

        document.Sign(signer.Id, signer, time.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}
