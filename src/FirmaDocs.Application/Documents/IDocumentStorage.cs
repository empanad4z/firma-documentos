using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Application.Documents;

/// <summary>Where the PDFs are kept (ADR 0013). Each file is written once, under a new id, and never overwritten.</summary>
public interface IDocumentStorage
{
    /// <summary>Saves a PDF of the document as a new file and returns its id, hash and length.</summary>
    Task<DocumentFile> SaveAsync(Guid clientId, Guid documentId, Stream content, CancellationToken cancellationToken);

    Task<Stream> OpenReadAsync(Guid clientId, Guid documentId, Guid fileId, CancellationToken cancellationToken);

    /// <summary>Removes a file that was saved but never committed. Does nothing if it does not exist.</summary>
    Task DeleteAsync(Guid clientId, Guid documentId, Guid fileId, CancellationToken cancellationToken);
}
