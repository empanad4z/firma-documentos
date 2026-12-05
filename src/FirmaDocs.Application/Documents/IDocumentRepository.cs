using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Application.Documents;

/// <summary>
/// Loads and adds documents with all their signers, for the operations that change them (ADR 0009).
/// <see cref="Persistence.IUnitOfWork"/> saves the changes.
/// </summary>
public interface IDocumentRepository
{
    /// <summary>A document of the current client (ADR 0008), or null.</summary>
    Task<Document?> FindAsync(Guid id, CancellationToken cancellationToken);

    void Add(Document document);
}
