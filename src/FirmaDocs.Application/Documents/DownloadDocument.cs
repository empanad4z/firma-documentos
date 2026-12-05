using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Application.Documents;

/// <summary>
/// The client downloads the original PDF in any state, and the signed copy once the document is COMPLETED
/// (docs/estados.md, note 6).
/// </summary>
public sealed class DownloadDocument(IDocumentRepository documents, IDocumentStorage storage)
{
    /// <returns>Null when the document does not exist for this client (404, ADR 0008).</returns>
    public async Task<DocumentPdf?> OriginalAsync(Guid documentId, CancellationToken cancellationToken)
    {
        var document = await documents.FindAsync(documentId, cancellationToken);
        return document is null ? null : await OpenAsync(document, document.OriginalFile, $"{document.Id}.pdf", cancellationToken);
    }

    /// <returns>Null when the document does not exist for this client (404, ADR 0008).</returns>
    /// <exception cref="Domain.DomainException">The document is not COMPLETED yet (409).</exception>
    public async Task<DocumentPdf?> SignedCopyAsync(Guid documentId, CancellationToken cancellationToken)
    {
        var document = await documents.FindAsync(documentId, cancellationToken);
        return document is null ? null : await OpenAsync(document, document.RequireSignedCopy(), $"{document.Id}-signed.pdf", cancellationToken);
    }

    private async Task<DocumentPdf> OpenAsync(Document document, DocumentFile file, string fileName, CancellationToken cancellationToken) =>
        new(await storage.OpenReadAsync(document.ClientId, document.Id, file.Id, cancellationToken), fileName);
}
