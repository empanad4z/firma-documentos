using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FirmaDocs.Application.Actors;
using FirmaDocs.Application.Idempotency;
using FirmaDocs.Application.Persistence;
using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Application.Documents;

/// <summary>
/// A client sends a PDF with its data and signers. The document is saved in RECEIVED with its "document.prepare"
/// job, and the client gets an answer right away; the worker prepares it later (requirement "1. Recepción").
/// </summary>
public sealed class ReceiveDocument(
    IDocumentRepository documents,
    IDocumentStorage storage,
    IIdempotencyStore idempotencyKeys,
    IUnitOfWork unitOfWork,
    ICurrentActor currentActor,
    TimeProvider time)
{
    public const string Operation = "documents.receive";

    /// <summary>A retry with the same key gets the same answer at least during this time.</summary>
    public static readonly TimeSpan IdempotencyRetention = TimeSpan.FromHours(24);

    /// <param name="pdf">A seekable stream: it is read once for the fingerprint and once to store it.</param>
    /// <param name="idempotencyKey">The request's Idempotency-Key header, if any.</param>
    public async Task<ReceiveDocumentResult> ExecuteAsync(
        ReceiveDocumentCommand command,
        Stream pdf,
        string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        if (currentActor.Actor is not { Type: ActorType.Client } client)
        {
            throw new InvalidOperationException("Only a client can send documents.");
        }

        var fingerprint = idempotencyKey is null ? null : Fingerprint(command, pdf);
        if (idempotencyKey is not null
            && await PreviousAnswer(client.Id, idempotencyKey, fingerprint!, cancellationToken) is { } previous)
        {
            return previous;
        }

        var now = time.GetUtcNow();
        var id = Guid.CreateVersion7(now);

        // The file goes first: if saving the document fails, an orphan file is left instead of a document without its PDF.
        var file = await storage.SaveAsync(client.Id, id, revision: 1, pdf, cancellationToken);
        var document = Document.Receive(
            id, command.Details, command.SigningOrder, command.ExpiresAt, command.Signers, file, client, now);
        var received = ReceivedDocument.From(document);

        documents.Add(document);
        if (idempotencyKey is not null)
        {
            idempotencyKeys.Add(new IdempotencyRecord(
                client.Id, idempotencyKey, Operation, fingerprint!, JsonSerializer.Serialize(received), now, now + IdempotencyRetention));
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (IdempotencyKeyTakenException) when (idempotencyKey is not null)
        {
            // A request with the same key was being processed at the same time and saved first: answer as it did.
            await storage.DeleteAsync(client.Id, id, file.Revision, cancellationToken);
            return await PreviousAnswer(client.Id, idempotencyKey, fingerprint!, cancellationToken)
                ?? throw new InvalidOperationException("The idempotency key was taken but cannot be found.");
        }

        return ReceiveDocumentResult.Accepted(received);
    }

    private async Task<ReceiveDocumentResult?> PreviousAnswer(
        Guid clientId,
        string key,
        string fingerprint,
        CancellationToken cancellationToken)
    {
        var record = await idempotencyKeys.FindAsync(clientId, key, cancellationToken);
        if (record is null)
        {
            return null;
        }

        return record.Operation == Operation && record.Fingerprint == fingerprint
            ? ReceiveDocumentResult.Accepted(JsonSerializer.Deserialize<ReceivedDocument>(record.Response)!)
            : ReceiveDocumentResult.IdempotencyKeyReused;
    }

    /// <summary>
    /// SHA-256 of the PDF and of the parsed data. The raw body cannot be used: the multipart boundary changes on
    /// every send, and so can the spacing of the JSON.
    /// </summary>
    private static string Fingerprint(ReceiveDocumentCommand command, Stream pdf)
    {
        var pdfHash = SHA256.HashData(pdf);
        pdf.Position = 0;

        var data = JsonSerializer.Serialize(command);
        var hash = SHA256.HashData([.. pdfHash, .. Encoding.UTF8.GetBytes(data)]);
        return Convert.ToHexStringLower(hash);
    }
}

/// <param name="Signers">In signing order.</param>
public sealed record ReceiveDocumentCommand(
    DocumentDetails Details,
    SigningOrder SigningOrder,
    DateTimeOffset? ExpiresAt,
    IReadOnlyList<NewSigner> Signers);

public sealed record ReceiveDocumentResult
{
    private ReceiveDocumentResult(ReceivedDocument? document) => Document = document;

    /// <summary>Received now, or earlier by a request with the same idempotency key and content.</summary>
    public ReceivedDocument? Document { get; }

    /// <summary>The idempotency key was already used for a different request (422 per the IETF draft).</summary>
    public bool IsIdempotencyKeyReused => Document is null;

    public static ReceiveDocumentResult IdempotencyKeyReused { get; } = new(document: null);

    public static ReceiveDocumentResult Accepted(ReceivedDocument document) => new(document);
}
