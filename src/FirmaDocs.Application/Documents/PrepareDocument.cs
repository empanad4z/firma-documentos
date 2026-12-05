using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Application.Documents;

/// <summary>
/// The "document.prepare" job: if the PDF is readable the flow opens (IN_PROGRESS); if not, the document is FAILED
/// with a reason support cannot retry (ADR 0014). <see cref="Jobs.ProcessJob"/> saves the result together with the
/// job's completion.
/// </summary>
public sealed class PrepareDocument(IDocumentRepository documents, IDocumentStorage storage, IPdfInspector pdfInspector, TimeProvider time)
{
    public async Task ExecuteAsync(Guid documentId, CancellationToken cancellationToken)
    {
        // Cancelled or already prepared: there is nothing left to do (ADR 0004, "omite lo que ya está hecho").
        var document = await documents.FindAsync(documentId, cancellationToken);
        if (document is not { Status: DocumentStatus.Received })
        {
            return;
        }

        bool readable;
        await using (var pdf = await storage.OpenReadAsync(document.ClientId, document.Id, document.OriginalFile.Id, cancellationToken))
        {
            readable = pdfInspector.IsReadable(pdf);
        }

        if (readable)
        {
            document.Prepare(Actor.System, time.GetUtcNow());
        }
        else
        {
            document.FailPreparation(FailureReason.PdfUnreadable, Actor.System, time.GetUtcNow());
        }
    }

    /// <summary>The job failed too many times for a platform reason: FAILED, so support can retry it (ADR 0005).</summary>
    public async Task GiveUpAsync(Guid documentId, CancellationToken cancellationToken)
    {
        var document = await documents.FindAsync(documentId, cancellationToken);
        if (document is { Status: DocumentStatus.Received })
        {
            document.FailPreparation(FailureReason.ProcessingError, Actor.System, time.GetUtcNow());
        }
    }
}
