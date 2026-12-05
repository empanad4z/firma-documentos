using FirmaDocs.Application.Actors;
using FirmaDocs.Application.Documents;

namespace FirmaDocs.Application.Signing;

/// <summary>
/// The signer downloads the original PDF with its token, under the same conditions as signing: PENDING, the document
/// IN_PROGRESS and before its expiration date (ADR 0007, docs/estados.md, note 6).
/// </summary>
public sealed class DownloadDocumentToSign(IDocumentRepository documents, IDocumentStorage storage, ICurrentActor currentActor, TimeProvider time)
{
    /// <returns>Null when the signer's document is not found (404).</returns>
    /// <exception cref="Domain.DomainException">The signer cannot act now (409).</exception>
    public async Task<DocumentPdf?> ExecuteAsync(CancellationToken cancellationToken)
    {
        var signer = CurrentSigner.Require(currentActor);
        var document = await documents.FindBySignerAsync(signer.Id, cancellationToken);
        if (document is null)
        {
            return null;
        }

        document.EnsureSignerCanAct(signer.Id, time.GetUtcNow(), "download");
        var content = await storage.OpenReadAsync(document.ClientId, document.Id, document.OriginalFile.Id, cancellationToken);
        return new DocumentPdf(content, $"{document.Id}.pdf");
    }
}
