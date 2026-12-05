using FirmaDocs.Application.Actors;
using FirmaDocs.Application.Persistence;
using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Application.Documents;

/// <summary>
/// The client changes the document's data while it is not finished (docs/estados.md, note 7). Only the fields the
/// request carries change, as in JSON Merge Patch (RFC 7396), except that metadata is replaced whole.
/// </summary>
public sealed class UpdateDocument(IDocumentRepository documents, IUnitOfWork unitOfWork, ICurrentActor currentActor, TimeProvider time)
{
    /// <returns>False when the document does not exist for this client (404, ADR 0008).</returns>
    /// <exception cref="Domain.DomainException">The document is finished (409).</exception>
    public async Task<bool> ExecuteAsync(Guid documentId, DocumentChanges changes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var client = currentActor.RequireClient();
        var document = await documents.FindAsync(documentId, cancellationToken);
        if (document is null)
        {
            return false;
        }

        var details = new DocumentDetails(
            changes.Title.Or(document.Title)!,
            changes.Description.Or(document.Description),
            changes.DocumentType.Or(document.DocumentType),
            changes.Metadata.Or(document.Metadata));

        document.Update(details, client, time.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}

/// <summary>The fields a PATCH carries. A field left out keeps its value; a field sent as null clears it.</summary>
/// <param name="Metadata">The client's JSON object, compact, or null to clear it.</param>
public sealed record DocumentChanges(
    Change<string> Title,
    Change<string> Description,
    Change<string> DocumentType,
    Change<string> Metadata);

/// <summary>A field of a partial update: left out, or sent with a value that may be null.</summary>
public readonly record struct Change<T>(bool IsSet, T? Value)
    where T : class
{
    public static Change<T> Unset => default;

    public static Change<T> To(T? value) => new(true, value);

    public T? Or(T? current) => IsSet ? Value : current;
}
