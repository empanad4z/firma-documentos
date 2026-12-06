using System.Buffers;
using System.Text;
using System.Text.Json;
using FirmaDocs.Application.Documents;
using FirmaDocs.Domain.Documents;
using FluentValidation;
using Microsoft.AspNetCore.Http.Features;

namespace FirmaDocs.Api.Documents;

/// <summary>
/// Reads and checks the multipart form of POST /documents: a "file" part with the PDF and a "document" part with
/// its data as JSON. Everything wrong answers 400 with the error of each field, before anything is saved, so a
/// rejected request never uses its idempotency key (ADR 0011, ADR 0014, ADR 0015).
/// </summary>
internal static class ReceiveDocumentForm
{
    public const string FilePart = "file";
    public const string DocumentPart = "document";

    /// <summary>The largest PDF (ADR 0013).</summary>
    public const long MaxPdfBytes = 10 * 1024 * 1024;

    /// <summary>The PDF plus room for the JSON part and the multipart boundaries.</summary>
    public const long MaxRequestBytes = MaxPdfBytes + 1024 * 1024;

    private static ReadOnlySpan<byte> PdfHeader => "%PDF-"u8;

    public static async Task<FormResult> ReadAsync(
        HttpContext context,
        IValidator<DocumentRequest> validator,
        JsonSerializerOptions jsonOptions,
        CancellationToken cancellationToken)
    {
        var request = context.Request;
        if (!request.HasFormContentType)
        {
            return FormResult.Invalid("body", "Send multipart/form-data with a 'file' part (the PDF) and a 'document' part (its data as JSON).");
        }

        // ADR 0013 answers 400 to a PDF over the limit: the request is cut before reading it whole.
        if (request.ContentLength > MaxRequestBytes)
        {
            return TooLarge();
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodySize)
        {
            bodySize.MaxRequestBodySize = MaxRequestBytes;
        }

        IFormCollection form;
        try
        {
            form = await request.ReadFormAsync(cancellationToken);
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return TooLarge();
        }
        catch (Exception exception) when (exception is BadHttpRequestException or InvalidDataException)
        {
            return FormResult.Invalid("body", "The multipart form is malformed.");
        }

        var errors = new Dictionary<string, string[]>();
        var file = form.Files.GetFile(FilePart);
        if (file is null)
        {
            errors[FilePart] = ["The 'file' part with the PDF is required."];
        }
        else if (await CheckPdfAsync(file, cancellationToken) is { } fileError)
        {
            errors[FilePart] = [fileError];
        }

        var document = ParseDocument(form[DocumentPart], jsonOptions, errors);
        if (document is not null)
        {
            var validation = await validator.ValidateAsync(document, cancellationToken);
            foreach (var (field, messages) in validation.ToDictionary())
            {
                errors[field] = messages;
            }
        }

        return errors.Count > 0 ? new FormResult(null, null, errors) : new FormResult(ToCommand(document!), file, null);
    }

    /// <summary>
    /// Only the first bytes are read: the API never interprets the PDF, and the worker checks that it is readable
    /// (ADR 0014). Neither the Content-Type nor the file name are trusted.
    /// </summary>
    internal static async Task<string?> CheckPdfAsync(IFormFile file, CancellationToken cancellationToken)
    {
        if (file.Length == 0)
        {
            return "The PDF is empty.";
        }

        if (file.Length > MaxPdfBytes)
        {
            return $"The PDF has more than {MaxPdfBytes / (1024 * 1024)} MB.";
        }

        var header = new byte[PdfHeader.Length];
        await using var stream = file.OpenReadStream();
        var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken);
        return read == header.Length && header.AsSpan().SequenceEqual(PdfHeader) ? null : "The file is not a PDF: it must start with %PDF-.";
    }

    private static DocumentRequest? ParseDocument(string? json, JsonSerializerOptions jsonOptions, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            errors[DocumentPart] = ["The 'document' part with the document's data as JSON is required."];
            return null;
        }

        try
        {
            var document = JsonSerializer.Deserialize<DocumentRequest>(json, jsonOptions);
            if (document is null)
            {
                errors[DocumentPart] = ["The 'document' part must be a JSON object."];
            }

            return document;
        }
        catch (JsonException exception)
        {
            errors[DocumentPart] = [$"The 'document' part is not valid JSON for a document: {exception.Message}"];
            return null;
        }
    }

    /// <summary>
    /// Builds the command from a valid request. The metadata is written compact and with its keys sorted, and the
    /// expiration in UTC, so a retry with other spacing, key order or time zone has the same idempotency fingerprint
    /// (ADR 0015).
    /// </summary>
    internal static ReceiveDocumentCommand ToCommand(DocumentRequest request)
    {
        var metadata = request.Metadata is { ValueKind: JsonValueKind.Object } value ? CanonicalJson(value) : null;
        DateTimeOffset? expiresAt = DocumentRequestValidator.TryParseExpiration(request.ExpiresAt, out var parsed)
            ? parsed.ToUniversalTime()
            : null;

        var details = new DocumentDetails(request.Title!.Trim(), request.Description, request.DocumentType, metadata);

        // With a template, as sent: the template gives the order, and each signer's index names its errors (ADR 0023).
        if (request.TemplateId is not null)
        {
            return new ReceiveDocumentCommand(
                details, null, expiresAt, [.. (request.Signers ?? []).Select(ToNewSigner)], Guid.Parse(request.TemplateId));
        }

        // In signing order: by position when given, otherwise as sent.
        var signers = request.Signers!
            .Select((signer, index) => (signer, order: signer.Position ?? index + 1))
            .OrderBy(pair => pair.order)
            .Select(pair => ToNewSigner(pair.signer))
            .ToList();

        return new ReceiveDocumentCommand(
            details,
            request.SigningOrder == DocumentRequestValidator.Sequential ? SigningOrder.Sequential : SigningOrder.Parallel,
            expiresAt,
            signers);
    }

    private static NewSigner ToNewSigner(SignerRequest signer) =>
        new(Rut.Parse(signer.Rut!), signer.Name!.Trim(), Email.Parse(signer.Email!), signer.Role?.Trim());

    /// <summary>
    /// Compact JSON with the keys of every object sorted, nested ones included; arrays keep their order. The metadata
    /// is stored as jsonb, which does not keep the key order either, so the client reads back the same content.
    /// </summary>
    internal static string CanonicalJson(JsonElement value)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            WriteCanonical(writer, value);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in value.EnumerateObject().OrderBy(property => property.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(writer, property.Value);
                }

                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in value.EnumerateArray())
                {
                    WriteCanonical(writer, item);
                }

                writer.WriteEndArray();
                break;

            default:
                value.WriteTo(writer);
                break;
        }
    }

    private static FormResult TooLarge() =>
        FormResult.Invalid(FilePart, $"The PDF has more than {MaxPdfBytes / (1024 * 1024)} MB.");

    internal sealed record FormResult(ReceiveDocumentCommand? Command, IFormFile? File, IDictionary<string, string[]>? Errors)
    {
        public static FormResult Invalid(string field, string message) => new(null, null, new Dictionary<string, string[]> { [field] = [message] });
    }
}
