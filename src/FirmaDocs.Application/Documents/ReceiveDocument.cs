using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FirmaDocs.Application.Actors;
using FirmaDocs.Application.Idempotency;
using FirmaDocs.Application.Persistence;
using FirmaDocs.Application.Templates;
using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Templates;

namespace FirmaDocs.Application.Documents;

/// <summary>
/// A client sends a PDF with its data and signers, or with a flow template that its signers fill (ADR 0023). The
/// document is saved in RECEIVED with its "document.prepare" job, and the client gets an answer right away; the
/// worker prepares it later (requirement "1. Recepción").
/// </summary>
public sealed class ReceiveDocument(
    IDocumentRepository documents,
    ITemplateRepository templates,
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
    /// <param name="idempotencyKey">The request's Idempotency-Key header, if any (ADR 0015).</param>
    public async Task<ReceiveDocumentResult> ExecuteAsync(
        ReceiveDocumentCommand command,
        Stream pdf,
        Guid? idempotencyKey,
        CancellationToken cancellationToken)
    {
        if (currentActor.Actor is not { Type: ActorType.Client } client)
        {
            throw new InvalidOperationException("Only a client can send documents.");
        }

        var fingerprint = idempotencyKey is null ? null : Fingerprint(command, pdf);
        if (idempotencyKey is { } key
            && await PreviousAnswer(client.Id, key, fingerprint!, cancellationToken) is { } previous)
        {
            return previous;
        }

        // After the idempotency key: a retry gets the same answer even if the template changed since (ADR 0023).
        var signingOrder = command.SigningOrder;
        var signers = command.Signers;
        if (command.TemplateId is { } templateId)
        {
            var template = await templates.FindAsync(templateId, cancellationToken);
            if (template is null)
            {
                return ReceiveDocumentResult.TemplateNotFound;
            }

            var fill = template.Fill(command.Signers);
            if (!fill.IsValid)
            {
                return ReceiveDocumentResult.TemplateNotFilled(fill.Errors);
            }

            (signingOrder, signers) = (fill.SigningOrder, fill.Signers);
        }

        var now = time.GetUtcNow();
        var id = Guid.CreateVersion7(now);

        // The file goes first: if saving the document fails, an orphan file is left instead of a document without its PDF.
        var file = await storage.SaveAsync(client.Id, id, pdf, cancellationToken);
        var document = Document.Receive(
            id,
            command.Details,
            signingOrder ?? throw new InvalidOperationException("Without a template, the request has a signing order."),
            command.ExpiresAt,
            signers,
            file,
            client,
            now,
            command.TemplateId);
        var received = ReceivedDocument.From(document);

        documents.Add(document);
        if (idempotencyKey is { } newKey)
        {
            idempotencyKeys.Add(new IdempotencyRecord(
                client.Id, newKey, Operation, fingerprint!, JsonSerializer.Serialize(received), now, now + IdempotencyRetention));
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (IdempotencyKeyTakenException) when (idempotencyKey is { } takenKey)
        {
            // A request with the same key was being processed at the same time and saved first: answer as it did.
            await storage.DeleteAsync(client.Id, id, file.Id, cancellationToken);
            return await PreviousAnswer(client.Id, takenKey, fingerprint!, cancellationToken)
                ?? throw new InvalidOperationException("The idempotency key was taken but cannot be found.");
        }

        return ReceiveDocumentResult.Accepted(received);
    }

    private async Task<ReceiveDocumentResult?> PreviousAnswer(
        Guid clientId,
        Guid key,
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
    /// SHA-256 of the PDF and of the parsed data, as sent: with the template's id, not the template filled. The raw
    /// body cannot be used: the multipart boundary changes on every send, and so can the spacing of the JSON.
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

/// <param name="SigningOrder">Null when a template gives it.</param>
/// <param name="Signers">
/// In signing order; with a template, as sent, each naming the role it takes, and only the roles it fills (ADR 0023).
/// </param>
/// <param name="TemplateId">The client's flow template that gives the order and the rest of the signers.</param>
public sealed record ReceiveDocumentCommand(
    DocumentDetails Details,
    SigningOrder? SigningOrder,
    DateTimeOffset? ExpiresAt,
    IReadOnlyList<NewSigner> Signers,
    Guid? TemplateId = null);

public sealed record ReceiveDocumentResult
{
    private ReceiveDocumentResult(
        ReceivedDocument? document = null,
        bool isIdempotencyKeyReused = false,
        bool isTemplateNotFound = false,
        IReadOnlyList<TemplateFillError>? templateErrors = null)
    {
        Document = document;
        IsIdempotencyKeyReused = isIdempotencyKeyReused;
        IsTemplateNotFound = isTemplateNotFound;
        TemplateErrors = templateErrors ?? [];
    }

    /// <summary>Received now, or earlier by a request with the same idempotency key and content.</summary>
    public ReceivedDocument? Document { get; }

    /// <summary>The idempotency key was already used for a different request (422 per the IETF draft).</summary>
    public bool IsIdempotencyKeyReused { get; }

    /// <summary>The client has no template with that id: 400, the same for another client's template (ADR 0023).</summary>
    public bool IsTemplateNotFound { get; }

    /// <summary>Why the signers sent do not fill the template (400, ADR 0023).</summary>
    public IReadOnlyList<TemplateFillError> TemplateErrors { get; }

    public static ReceiveDocumentResult IdempotencyKeyReused { get; } = new(isIdempotencyKeyReused: true);

    public static ReceiveDocumentResult TemplateNotFound { get; } = new(isTemplateNotFound: true);

    public static ReceiveDocumentResult TemplateNotFilled(IReadOnlyList<TemplateFillError> errors) => new(templateErrors: errors);

    public static ReceiveDocumentResult Accepted(ReceivedDocument document) => new(document);
}
