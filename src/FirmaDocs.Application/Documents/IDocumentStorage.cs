using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Application.Documents;

/// <summary>Where the PDFs are kept. Each version is a separate file that is never overwritten.</summary>
public interface IDocumentStorage
{
    /// <summary>Saves a new version of the document's PDF and returns its hash and length.</summary>
    /// <exception cref="IOException">The version already exists.</exception>
    Task<DocumentFile> SaveAsync(Guid clientId, Guid documentId, int revision, Stream content, CancellationToken cancellationToken);

    Task<Stream> OpenReadAsync(Guid clientId, Guid documentId, int revision, CancellationToken cancellationToken);

    /// <summary>Removes a version that was saved but never committed. Does nothing if it does not exist.</summary>
    Task DeleteAsync(Guid clientId, Guid documentId, int revision, CancellationToken cancellationToken);
}
