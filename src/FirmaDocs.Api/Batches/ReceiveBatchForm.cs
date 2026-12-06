using System.Text.Json;
using FirmaDocs.Api.Documents;
using FirmaDocs.Api.Validation;
using FirmaDocs.Application.Batches;
using FirmaDocs.Domain.Batches;
using FluentValidation;
using Microsoft.AspNetCore.Http.Features;

namespace FirmaDocs.Api.Batches;

/// <summary>
/// Reads and checks the multipart form of POST /batches: a "batch" part with {"documents": […]} as JSON and one part
/// per PDF, which each document names in "file" (ADR 0024). A wrong request answers 400 before anything is saved; a
/// wrong document becomes an invalid item, with its errors named by its place in the batch, and the rest go on.
/// </summary>
internal static class ReceiveBatchForm
{
    public const string BatchPart = "batch";
    public const string FileField = "file";

    public static async Task<BatchFormResult> ReadAsync(
        HttpContext context,
        IValidator<DocumentRequest> validator,
        JsonSerializerOptions jsonOptions,
        CancellationToken cancellationToken)
    {
        var request = context.Request;
        if (!request.HasFormContentType)
        {
            return BatchFormResult.Invalid(
                "body", "Send multipart/form-data with a 'batch' part ({\"documents\": […]} as JSON) and one part per PDF.");
        }

        // ADR 0024: the whole request, PDFs and data, is cut at the limit before it is read whole.
        if (request.ContentLength > Batch.MaxRequestBytes)
        {
            return TooLarge();
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodySize)
        {
            bodySize.MaxRequestBodySize = Batch.MaxRequestBytes;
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
            return BatchFormResult.Invalid("body", "The multipart form is malformed.");
        }

        var json = form[BatchPart].ToString();
        if (string.IsNullOrWhiteSpace(json))
        {
            return BatchFormResult.Invalid(BatchPart, "The 'batch' part with {\"documents\": […]} as JSON is required.");
        }

        JsonDocument batch;
        try
        {
            batch = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            return BatchFormResult.Invalid(BatchPart, $"The 'batch' part is not valid JSON: {exception.Message}");
        }

        using (batch)
        {
            if (batch.RootElement.ValueKind != JsonValueKind.Object
                || !batch.RootElement.TryGetProperty("documents", out var documents)
                || documents.ValueKind != JsonValueKind.Array)
            {
                return BatchFormResult.Invalid("documents", "The 'batch' part must be {\"documents\": […]}, with the documents as an array.");
            }

            if (documents.GetArrayLength() is 0 or > Batch.MaxDocuments)
            {
                return BatchFormResult.Invalid("documents", $"A batch has between 1 and {Batch.MaxDocuments} documents.");
            }

            var items = new List<BatchItem>();
            var index = 0;
            foreach (var document in documents.EnumerateArray())
            {
                items.Add(await ReadDocumentAsync(index++, document, form, validator, jsonOptions, cancellationToken));
            }

            return new BatchFormResult(items, null);
        }
    }

    /// <summary>One document: its data as a single document's, plus the part with its PDF.</summary>
    private static async Task<BatchItem> ReadDocumentAsync(
        int index,
        JsonElement document,
        IFormCollection form,
        IValidator<DocumentRequest> validator,
        JsonSerializerOptions jsonOptions,
        CancellationToken cancellationToken)
    {
        var prefix = BatchItem.FieldPrefix(index);
        var data = ReceiveDocumentForm.CanonicalJson(document);
        if (document.ValueKind != JsonValueKind.Object)
        {
            return Invalid(index, $"documents[{index}]", "Each document is an object with its data and the 'file' with its PDF.", data, null);
        }

        var errors = new Dictionary<string, string[]>();
        var file = await FindPdfAsync(document, form, prefix, errors, cancellationToken);

        DocumentRequest? request = null;
        try
        {
            request = document.Deserialize<DocumentRequest>(jsonOptions);
        }
        catch (JsonException exception)
        {
            errors[$"documents[{index}]"] = [$"The document is not valid JSON for a document: {exception.Message}"];
        }

        if (request is not null)
        {
            var validation = await validator.ValidateAsync(request, cancellationToken);
            foreach (var (field, messages) in validation.ToDictionary())
            {
                errors[prefix + field] = messages;
            }
        }

        if (errors.Count > 0 || request is null || file is null)
        {
            return new InvalidBatchItem(index, errors, data, file is null ? null : file.OpenReadStream);
        }

        return new ValidBatchItem(index, ReceiveDocumentForm.ToCommand(request), file.OpenReadStream);
    }

    /// <summary>The part the document names in "file", if it exists and looks like a PDF; otherwise its error.</summary>
    private static async Task<IFormFile?> FindPdfAsync(
        JsonElement document, IFormCollection form, string prefix, Dictionary<string, string[]> errors, CancellationToken cancellationToken)
    {
        if (!document.TryGetProperty(FileField, out var name) || name.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(name.GetString()))
        {
            errors[prefix + FileField] = ["'file' must name the part of the request with the document's PDF."];
            return null;
        }

        // The errors below repeat the name, and a partial answer keeps them in jsonb for the idempotency key (ADR 0015),
        // which PostgreSQL refuses with U+0000: such a name answers as any other text with it (ADR 0011).
        if (NulCharacter.IsIn(name))
        {
            errors[prefix + FileField] = [NulCharacter.MessageFor(FileField)];
            return null;
        }

        var files = form.Files.GetFiles(name.GetString()!);
        if (files.Count != 1)
        {
            errors[prefix + FileField] = [files.Count == 0
                ? $"The request has no part named '{name.GetString()}' with a PDF."
                : $"The request has more than one part named '{name.GetString()}'."];
            return null;
        }

        if (await ReceiveDocumentForm.CheckPdfAsync(files[0], cancellationToken) is { } error)
        {
            errors[prefix + FileField] = [error];
            return null;
        }

        return files[0];
    }

    private static InvalidBatchItem Invalid(int index, string field, string message, string data, Func<Stream>? openPdf) =>
        new(index, new Dictionary<string, string[]> { [field] = [message] }, data, openPdf);

    private static BatchFormResult TooLarge() =>
        BatchFormResult.Invalid("body", $"The batch has more than {Batch.MaxRequestBytes / (1024 * 1024)} MB.");

    /// <param name="Items">Every document of the batch, in order, valid or not.</param>
    /// <param name="Errors">Errors of the request as a whole: nothing is received (400).</param>
    internal sealed record BatchFormResult(IReadOnlyList<BatchItem>? Items, IDictionary<string, string[]>? Errors)
    {
        public static BatchFormResult Invalid(string field, string message) =>
            new(null, new Dictionary<string, string[]> { [field] = [message] });
    }
}
