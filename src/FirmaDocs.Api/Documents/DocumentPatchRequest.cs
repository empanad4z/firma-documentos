using System.Reflection;
using System.Text;
using System.Text.Json;
using FirmaDocs.Api.Validation;
using FirmaDocs.Application.Documents;
using FirmaDocs.Domain.Documents;
using FluentValidation;

namespace FirmaDocs.Api.Documents;

/// <summary>
/// Body of PATCH /documents/{id}, as in JSON Merge Patch (RFC 7396): a field left out keeps its value and a field sent
/// as null clears it. The exception is metadata, which is replaced whole instead of merged key by key: the API does not
/// interpret the client's metadata, and so its 4 KB limit is checked on what arrives, without reading the document.
/// Only the document's data can change (docs/estados.md, note 7). It is read by hand because a typed body cannot tell
/// a field left out from one sent as null.
/// </summary>
public sealed class DocumentPatchRequest
{
    public const string TitleField = "title";
    public const string DescriptionField = "description";
    public const string DocumentTypeField = "documentType";
    public const string MetadataField = "metadata";

    internal static readonly string[] Updatable = [TitleField, DescriptionField, DocumentTypeField, MetadataField];

    private DocumentPatchRequest(string? invalidJson, Dictionary<string, JsonElement> fields)
    {
        InvalidJson = invalidJson;
        Fields = fields;
    }

    /// <summary>Why the body is not a JSON object, or null when it is one.</summary>
    public string? InvalidJson { get; }

    /// <summary>The fields sent, by name as in the JSON.</summary>
    public IReadOnlyDictionary<string, JsonElement> Fields { get; }

    internal IEnumerable<string> NotUpdatable => Fields.Keys.Where(name => !Updatable.Contains(name, StringComparer.Ordinal));

    /// <summary>Binds the body for the minimal API (ADR 0011); the validator then answers each wrong field by name.</summary>
    public static async ValueTask<DocumentPatchRequest> BindAsync(HttpContext context, ParameterInfo parameter)
    {
        ArgumentNullException.ThrowIfNull(context);
        try
        {
            using var body = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
            if (body.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new("The body must be a JSON object.", []);
            }

            var fields = body.RootElement.EnumerateObject()
                .GroupBy(property => property.Name, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Last().Value.Clone(), StringComparer.Ordinal);
            return new(null, fields);
        }
        catch (JsonException exception)
        {
            return new($"The body is not valid JSON: {exception.Message}", []);
        }
    }

    /// <summary>The changes of a request the validator accepted.</summary>
    public DocumentChanges ToChanges() =>
        new(
            Text(TitleField, trim: true),
            Text(DescriptionField),
            Text(DocumentTypeField),
            Fields.TryGetValue(MetadataField, out var metadata)
                ? Change<string>.To(metadata.ValueKind == JsonValueKind.Object ? ReceiveDocumentForm.CanonicalJson(metadata) : null)
                : Change<string>.Unset);

    internal bool IsStringOrNull(string field) =>
        !Fields.TryGetValue(field, out var value) || value.ValueKind is JsonValueKind.String or JsonValueKind.Null;

    internal int Length(string field) =>
        Fields.TryGetValue(field, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()!.Length : 0;

    private Change<string> Text(string field, bool trim = false) =>
        Fields.TryGetValue(field, out var value)
            ? Change<string>.To(value.ValueKind == JsonValueKind.String ? (trim ? value.GetString()!.Trim() : value.GetString()) : null)
            : Change<string>.Unset;
}

internal sealed class DocumentPatchRequestValidator : AbstractValidator<DocumentPatchRequest>
{
    private const string Body = "body";

    public DocumentPatchRequestValidator()
    {
        RuleFor(request => request.InvalidJson)
            .Null()
            .OverridePropertyName(Body)
            .WithMessage(request => request.InvalidJson);

        When(request => request.InvalidJson is null, () =>
        {
            RuleFor(request => request.Fields)
                .Must(fields => fields.Count > 0)
                .OverridePropertyName(Body)
                .WithMessage("Send at least one of: title, description, documentType, metadata.");

            // Each field that cannot change answers under its own name, e.g. "expiresAt".
            RuleFor(request => request).Custom((request, context) =>
            {
                foreach (var name in request.NotUpdatable)
                {
                    context.AddFailure(
                        name,
                        $"'{name}' cannot be updated: only title, description, documentType and metadata. "
                        + "To change a signer, replace it; for another PDF, cancel and send a new document.");
                }
            });

            RuleFor(request => request)
                .Must(request => request.Fields.TryGetValue(DocumentPatchRequest.TitleField, out var title)
                    && title.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(title.GetString())
                    && title.GetString()!.Trim().Length <= Document.TitleMaxLength)
                .OverridePropertyName(DocumentPatchRequest.TitleField)
                .WithMessage($"'title' cannot be empty or null, and has at most {Document.TitleMaxLength} characters.")
                .When(request => request.Fields.ContainsKey(DocumentPatchRequest.TitleField));

            RuleFor(request => request)
                .Must(request => request.IsStringOrNull(DocumentPatchRequest.DescriptionField)
                    && request.Length(DocumentPatchRequest.DescriptionField) <= Document.DescriptionMaxLength)
                .OverridePropertyName(DocumentPatchRequest.DescriptionField)
                .WithMessage($"'description' must be text of at most {Document.DescriptionMaxLength} characters, or null.");

            RuleFor(request => request)
                .Must(request => request.IsStringOrNull(DocumentPatchRequest.DocumentTypeField)
                    && request.Length(DocumentPatchRequest.DocumentTypeField) <= Document.DocumentTypeMaxLength)
                .OverridePropertyName(DocumentPatchRequest.DocumentTypeField)
                .WithMessage($"'documentType' must be text of at most {Document.DocumentTypeMaxLength} characters, or null.");

            RuleFor(request => request.Fields)
                .Must(fields => !fields.TryGetValue(DocumentPatchRequest.MetadataField, out var metadata)
                    || metadata.ValueKind == JsonValueKind.Null
                    || (metadata.ValueKind == JsonValueKind.Object
                        && Encoding.UTF8.GetByteCount(metadata.GetRawText()) <= DocumentRequestValidator.MetadataMaxBytes))
                .OverridePropertyName(DocumentPatchRequest.MetadataField)
                .WithMessage($"'metadata' must be a JSON object of at most {DocumentRequestValidator.MetadataMaxBytes} bytes, or null.");

            foreach (var field in DocumentPatchRequest.Updatable)
            {
                RuleFor(request => request.Fields)
                    .Must(fields => !fields.TryGetValue(field, out var value) || !NulCharacter.IsIn(value))
                    .OverridePropertyName(field)
                    .WithMessage(NulCharacter.MessageFor(field));
            }
        });
    }
}
