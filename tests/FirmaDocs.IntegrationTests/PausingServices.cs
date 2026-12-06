using FirmaDocs.Application.Batches;
using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Application.Mailbox;
using FirmaDocs.Application.Templates;
using FirmaDocs.Domain.Batches;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Templates;

namespace FirmaDocs.IntegrationTests;

// Decorators that call a Hook at the point where a race is decided; see Races.cs.

/// <summary>
/// Pauses after the PDF is saved: in POST /documents that comes after looking up the idempotency key and before
/// saving the document, so two requests that pause here have both seen no previous answer.
/// </summary>
internal sealed class PausingDocumentStorage(IDocumentStorage inner, Hook afterSave) : IDocumentStorage
{
    public async Task<DocumentFile> SaveAsync(Guid clientId, Guid documentId, Stream content, CancellationToken cancellationToken)
    {
        var file = await inner.SaveAsync(clientId, documentId, content, cancellationToken);
        await afterSave.WaitAsync();
        return file;
    }

    public Task<Stream> OpenReadAsync(Guid clientId, Guid documentId, Guid fileId, CancellationToken cancellationToken) =>
        inner.OpenReadAsync(clientId, documentId, fileId, cancellationToken);

    public Task DeleteAsync(Guid clientId, Guid documentId, Guid fileId, CancellationToken cancellationToken) =>
        inner.DeleteAsync(clientId, documentId, fileId, cancellationToken);
}

/// <summary>
/// Pauses before writing the invitation: in the token endpoint that comes after the document was read and changed,
/// and before it is saved.
/// </summary>
internal sealed class PausingDemoMailbox(IDemoMailbox inner, Hook beforeAdd) : IDemoMailbox
{
    public void Add(MailboxMessage message)
    {
        beforeAdd.Wait();
        inner.Add(message);
    }

    public Task<IReadOnlyList<MailboxMessage>> ListAsync(string email, CancellationToken cancellationToken) =>
        inner.ListAsync(email, cancellationToken);
}

/// <summary>
/// Pauses before checking the PDF: in the "document.prepare" job that comes after the document was read and before
/// it is changed and saved.
/// </summary>
internal sealed class PausingPdfInspector(IPdfInspector inner, Hook beforeCheck) : IPdfInspector
{
    public bool IsReadable(Stream pdf)
    {
        beforeCheck.Wait();
        return inner.IsReadable(pdf);
    }
}

/// <summary>
/// Pauses after a document is read for a change: two operations that pause here change the same version, and only the
/// first to save succeeds (ADR 0010).
/// </summary>
internal sealed class PausingDocumentRepository(IDocumentRepository inner, Hook afterRead) : IDocumentRepository
{
    public async Task<Document?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        var document = await inner.FindAsync(id, cancellationToken);
        await afterRead.WaitAsync();
        return document;
    }

    public async Task<Document?> FindBySignerAsync(Guid signerId, CancellationToken cancellationToken)
    {
        var document = await inner.FindBySignerAsync(signerId, cancellationToken);
        await afterRead.WaitAsync();
        return document;
    }

    public async Task<Document?> FindForSupportAsync(Guid id, CancellationToken cancellationToken)
    {
        var document = await inner.FindForSupportAsync(id, cancellationToken);
        await afterRead.WaitAsync();
        return document;
    }

    public void Add(Document document) => inner.Add(document);
}

/// <summary>
/// Pauses after the due notices are locked: a notifier that pauses here holds their rows, with its reservation not yet
/// committed, while another notifier looks for notices.
/// </summary>
internal sealed class PausingOutbox(IOutbox inner, Hook afterNoticesLocked) : IOutbox
{
    public Task<OutboxMessage?> FindAsync(Guid jobId, CancellationToken cancellationToken) => inner.FindAsync(jobId, cancellationToken);

    public void Add(OutboxMessage message) => inner.Add(message);

    public Task<IReadOnlyList<OutboxMessage>> LockDueJobsAsync(DateTimeOffset now, int count, CancellationToken cancellationToken) =>
        inner.LockDueJobsAsync(now, count, cancellationToken);

    public async Task<IReadOnlyList<OutboxMessage>> LockDueNoticesAsync(
        DateTimeOffset now, int count, IReadOnlyDictionary<Guid, int> sendingByClient, int perClient, CancellationToken cancellationToken)
    {
        var notices = await inner.LockDueNoticesAsync(now, count, sendingByClient, perClient, cancellationToken);
        await afterNoticesLocked.WaitAsync();
        return notices;
    }

    public Task<int> DeleteCompletedBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        inner.DeleteCompletedBeforeAsync(cutoff, cancellationToken);

    public Task<int> DeleteFailedBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        inner.DeleteFailedBeforeAsync(cutoff, cancellationToken);
}

/// <summary>
/// Pauses after a template is read for a change: a replacement that pauses here saves after another one that read the
/// same template, and must still leave its own definition whole (ADR 0023).
/// </summary>
internal sealed class PausingTemplateRepository(ITemplateRepository inner, Hook afterRead) : ITemplateRepository
{
    public async Task<FlowTemplate?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        var template = await inner.FindAsync(id, cancellationToken);
        await afterRead.WaitAsync();
        return template;
    }

    public void Add(FlowTemplate template) => inner.Add(template);

    public void Update(FlowTemplate template) => inner.Update(template);

    public void Remove(FlowTemplate template) => inner.Remove(template);
}

/// <summary>
/// Pauses after a batch is read to finish it: two dispatchers that pause here both see it unfinished, and only the first
/// to save records its notice (ADR 0025).
/// </summary>
internal sealed class PausingBatchRepository(IBatchRepository inner, Hook afterRead) : IBatchRepository
{
    public async Task<Batch?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        var batch = await inner.FindAsync(id, cancellationToken);
        await afterRead.WaitAsync();
        return batch;
    }

    public void Add(Batch batch) => inner.Add(batch);
}
