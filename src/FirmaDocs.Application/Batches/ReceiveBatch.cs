using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FirmaDocs.Application.Actors;
using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Idempotency;
using FirmaDocs.Application.Persistence;
using FirmaDocs.Application.Templates;
using FirmaDocs.Domain.Batches;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Templates;

namespace FirmaDocs.Application.Batches;

/// <summary>
/// A client sends several documents in one request (requirement "1. Recepción de documentos"). The valid ones are
/// received like a single document, in one transaction with the batch; the invalid ones are answered with their
/// errors, by their place in the batch (ADR 0024).
/// </summary>
public sealed class ReceiveBatch(
    IBatchRepository batches,
    IDocumentRepository documents,
    ITemplateRepository templates,
    IDocumentStorage storage,
    IIdempotencyStore idempotencyKeys,
    IUnitOfWork unitOfWork,
    ICurrentActor currentActor,
    TimeProvider time)
{
    public const string Operation = "batches.create";

    /// <summary>A retry with the same key gets the same answer at least during this time (ADR 0015).</summary>
    public static readonly TimeSpan IdempotencyRetention = TimeSpan.FromHours(24);

    /// <param name="items">Every document of the request, in the order sent, valid or not.</param>
    /// <param name="idempotencyKey">The request's Idempotency-Key header, if any (ADR 0015).</param>
    public async Task<ReceiveBatchResult> ExecuteAsync(
        IReadOnlyList<BatchItem> items, Guid? idempotencyKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        var client = currentActor.RequireClient();

        var fingerprint = idempotencyKey is null ? null : Fingerprint(items);
        if (idempotencyKey is { } key
            && await PreviousAnswer(client.Id, key, fingerprint!, cancellationToken) is { } previous)
        {
            return previous;
        }

        // After the idempotency key, as for a single document: a retry gets the same answer even if a template changed
        // since (ADR 0023). Each template is read once, however many documents use it.
        var templateCache = new Dictionary<Guid, FlowTemplate?>();
        var accepted = new List<(ValidBatchItem Item, DocumentFlow Flow)>();
        var errors = new Dictionary<string, string[]>();
        foreach (var item in items.OrderBy(item => item.Index))
        {
            switch (item)
            {
                case InvalidBatchItem invalid:
                    foreach (var (field, messages) in invalid.Errors)
                    {
                        errors[field] = messages;
                    }

                    break;

                case ValidBatchItem valid:
                    var flow = await DocumentFlow.ResolveAsync(valid.Command, templates, cancellationToken, templateCache);
                    if (flow.IsValid)
                    {
                        accepted.Add((valid, flow));
                    }
                    else
                    {
                        AddTemplateErrors(errors, valid.Index, flow);
                    }

                    break;
            }
        }

        // Nothing to process: no batch is created and the key stays free, as with any 400 (ADR 0015, ADR 0024).
        if (accepted.Count == 0)
        {
            return ReceiveBatchResult.NothingAccepted(errors);
        }

        var now = time.GetUtcNow();
        var batchId = Guid.CreateVersion7(now);
        var saved = new List<(Guid DocumentId, Guid FileId)>();
        var received = new List<BatchDocument>();
        foreach (var (item, flow) in accepted)
        {
            var id = Guid.CreateVersion7(now);

            // The files go first, as for a single document: if saving fails, orphan files are left (ADR 0013).
            DocumentFile file;
            await using (var pdf = item.OpenPdf())
            {
                file = await storage.SaveAsync(client.Id, id, pdf, cancellationToken);
            }

            saved.Add((id, file.Id));
            var document = Document.Receive(
                id, item.Command.Details, flow.SigningOrder, item.Command.ExpiresAt, flow.Signers, file, client, now, item.Command.TemplateId, batchId);
            documents.Add(document);
            received.Add(BatchDocument.From(item.Index, document));
        }

        batches.Add(Batch.Receive(batchId, client, accepted.Count, items.Count - accepted.Count, now));
        var answer = new BatchReceived(batchId, ToMicroseconds(now), received, errors);
        if (idempotencyKey is { } newKey)
        {
            idempotencyKeys.Add(new IdempotencyRecord(
                client.Id, newKey, Operation, fingerprint!, JsonSerializer.Serialize(answer), now, now + IdempotencyRetention));
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (IdempotencyKeyTakenException) when (idempotencyKey is { } takenKey)
        {
            // A request with the same key was being processed at the same time and saved first: answer as it did.
            foreach (var (documentId, fileId) in saved)
            {
                await storage.DeleteAsync(client.Id, documentId, fileId, cancellationToken);
            }

            return await PreviousAnswer(client.Id, takenKey, fingerprint!, cancellationToken)
                ?? throw new InvalidOperationException("The idempotency key was taken but cannot be found.");
        }

        return ReceiveBatchResult.Accepted(answer);
    }

    /// <summary>The template's errors, named as the API names the rest: by the document's place in the batch.</summary>
    private static void AddTemplateErrors(Dictionary<string, string[]> errors, int index, DocumentFlow flow)
    {
        if (flow.IsTemplateNotFound)
        {
            errors[$"{BatchItem.FieldPrefix(index)}templateId"] = [DocumentFlow.TemplateNotFoundMessage];
            return;
        }

        foreach (var group in flow.TemplateErrors.GroupBy(error =>
            BatchItem.FieldPrefix(index) + (error.SignerIndex is { } signer ? $"signers[{signer}].{error.Field}" : "signers")))
        {
            errors[group.Key] = [.. group.Select(error => error.Message)];
        }
    }

    // PostgreSQL keeps microseconds, so the answer reads the same as a later GET /batches/{id}, as a template's does.
    private static DateTimeOffset ToMicroseconds(DateTimeOffset value) =>
        value.AddTicks(-(value.UtcTicks % TimeSpan.TicksPerMicrosecond));

    private async Task<ReceiveBatchResult?> PreviousAnswer(
        Guid clientId, Guid key, string fingerprint, CancellationToken cancellationToken)
    {
        var record = await idempotencyKeys.FindAsync(clientId, key, cancellationToken);
        if (record is null)
        {
            return null;
        }

        return record.Operation == Operation && record.Fingerprint == fingerprint
            ? ReceiveBatchResult.Accepted(JsonSerializer.Deserialize<BatchReceived>(record.Response)!)
            : ReceiveBatchResult.IdempotencyKeyReused;
    }

    /// <summary>
    /// The fingerprints of the documents, in order (ADR 0024): a valid one's is a single document's (its PDF and its
    /// parsed data); an invalid one's, its PDF, if found, and its data as compact JSON with sorted keys.
    /// </summary>
    private static string Fingerprint(IReadOnlyList<BatchItem> items)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var item in items.OrderBy(item => item.Index))
        {
            switch (item)
            {
                case ValidBatchItem valid:
                    using (var pdf = valid.OpenPdf())
                    {
                        hash.AppendData(ReceiveDocument.FingerprintOf(valid.Command, pdf));
                    }

                    break;

                case InvalidBatchItem invalid:
                    byte[] pdfHash = [];
                    if (invalid.OpenPdf is { } open)
                    {
                        using var pdf = open();
                        pdfHash = SHA256.HashData(pdf);
                    }

                    hash.AppendData(SHA256.HashData([.. pdfHash, .. Encoding.UTF8.GetBytes(invalid.Data)]));
                    break;
            }
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}

/// <summary>One document of a batch request, as the API read it (ADR 0024).</summary>
/// <param name="Index">Its place in the request's "documents", from 0.</param>
public abstract record BatchItem(int Index)
{
    /// <summary>How its errors are named, as in a 400: documents[1].signers[0].rut.</summary>
    public static string FieldPrefix(int index) => $"documents[{index}].";
}

/// <summary>A document whose data and PDF passed the API's checks; its template, if any, is checked here.</summary>
/// <param name="OpenPdf">Opens its PDF to read it from the start; two documents may share the same part.</param>
public sealed record ValidBatchItem(int Index, ReceiveDocumentCommand Command, Func<Stream> OpenPdf) : BatchItem(Index);

/// <summary>A document the API rejected, with its errors already named by its place in the batch.</summary>
/// <param name="Data">Its data as sent, compact and with sorted keys, for the fingerprint.</param>
/// <param name="OpenPdf">Its PDF, if the part it names exists, for the fingerprint.</param>
public sealed record InvalidBatchItem(int Index, IReadOnlyDictionary<string, string[]> Errors, string Data, Func<Stream>? OpenPdf)
    : BatchItem(Index);

/// <summary>
/// What the client gets back when a batch is received: the documents created and the errors of the rest. It carries
/// no secrets, so a retry with the same idempotency key can get it again exactly as it was (ADR 0015).
/// </summary>
/// <param name="Errors">By field, named by the document's place in the batch; empty when every document was created.</param>
public sealed record BatchReceived(
    Guid Id, DateTimeOffset CreatedAt, IReadOnlyList<BatchDocument> Documents, IReadOnlyDictionary<string, string[]> Errors);

/// <summary>A document created with the batch, as a single one is answered, with its place in the batch.</summary>
public sealed record BatchDocument(int Index, Guid Id, DocumentStatus Status, IReadOnlyList<ReceivedSigner> Signers)
{
    public static BatchDocument From(int index, Document document)
    {
        var received = ReceivedDocument.From(document);
        return new BatchDocument(index, received.Id, received.Status, received.Signers);
    }
}

public sealed record ReceiveBatchResult
{
    private ReceiveBatchResult(BatchReceived? batch, IReadOnlyDictionary<string, string[]>? errors, bool isIdempotencyKeyReused)
    {
        Batch = batch;
        Errors = errors ?? new Dictionary<string, string[]>();
        IsIdempotencyKeyReused = isIdempotencyKeyReused;
    }

    /// <summary>Received now, or earlier by a request with the same idempotency key and content.</summary>
    public BatchReceived? Batch { get; }

    /// <summary>When no document was valid: every error, for a 400 (ADR 0024).</summary>
    public IReadOnlyDictionary<string, string[]> Errors { get; }

    /// <summary>The idempotency key was already used for a different request (422, ADR 0015).</summary>
    public bool IsIdempotencyKeyReused { get; }

    public static ReceiveBatchResult IdempotencyKeyReused { get; } = new(null, null, isIdempotencyKeyReused: true);

    public static ReceiveBatchResult NothingAccepted(IReadOnlyDictionary<string, string[]> errors) => new(null, errors, false);

    public static ReceiveBatchResult Accepted(BatchReceived batch) => new(batch, null, false);
}
