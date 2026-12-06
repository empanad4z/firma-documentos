using System.Text.Json.Nodes;
using FirmaDocs.Api.Batches;
using FirmaDocs.Api.Documents;
using FirmaDocs.Api.Validation;
using FirmaDocs.Domain.Batches;
using FirmaDocs.Domain.Documents;
using Microsoft.OpenApi;

namespace FirmaDocs.Api.OpenApi;

/// <summary>
/// Describes in the OpenAPI document what the endpoints read by hand, which the generator cannot see: the multipart
/// forms of POST /documents and POST /batches, the JSON Merge Patch body of PATCH /documents/{id} and the
/// Idempotency-Key header (ADR 0011, ADR 0015). The part and header names come from the code that reads them.
/// </summary>
internal static class RequestDocumentation
{
    // Written out to read them, sent compact: Swagger UI shows each text part in a single-line field.
    private static readonly string DocumentExample = Compact("""
        {
          "title": "Contrato laboral",
          "description": "Contrato a plazo fijo",
          "documentType": "Contrato",
          "metadata": { "employeeId": "E-42" },
          "signingOrder": "SEQUENTIAL",
          "expiresAt": "2030-12-31T23:59:00-03:00",
          "signers": [
            { "rut": "11.111.111-1", "name": "Ana Rojas", "email": "ana@example.com", "position": 1 },
            { "rut": "12.345.678-5", "name": "Recursos Humanos", "email": "rrhh@example.com", "position": 2 }
          ]
        }
        """);

    private const string FirstBatchPart = "pdf1";
    private const string SecondBatchPart = "pdf2";

    private static readonly string BatchExample = Compact($$"""
        {
          "documents": [
            {
              "file": "{{FirstBatchPart}}", "title": "Finiquito Juan Rojas", "signingOrder": "PARALLEL",
              "signers": [ { "rut": "11.111.111-1", "name": "Juan Rojas", "email": "juan@example.com" } ]
            },
            {
              "file": "{{SecondBatchPart}}", "title": "Finiquito Ana Soto", "signingOrder": "PARALLEL",
              "signers": [ { "rut": "12.345.678-5", "name": "Ana Soto", "email": "ana@example.com" } ]
            }
          ]
        }
        """);

    private static readonly string PdfRules =
        $"Not empty, up to {ReceiveDocumentForm.MaxPdfBytes / (1024 * 1024)} MB and starting with %PDF-; "
        + "the worker checks later that it can be read (FAILED with PDF_UNREADABLE otherwise).";

    private static readonly string DocumentFields =
        $"title (required, up to {Document.TitleMaxLength} characters), description and documentType (optional), metadata "
        + $"(optional JSON object of up to {DocumentRequestValidator.MetadataMaxBytes} bytes), signingOrder (SEQUENTIAL or "
        + $"PARALLEL), expiresAt (optional, in the future, ISO 8601 with a time zone) and 1 to {Document.MaxSigners} signers with rut, name, email and "
        + "position (required in SEQUENTIAL; in PARALLEL, all or none). With templateId, leave out signingOrder and "
        + "position, and give each signer the role it takes.";

    /// <summary>POST /documents: the PDF in "file" and its data, as JSON, in "document" (ReceiveDocumentForm).</summary>
    public static RouteHandlerBuilder AcceptsDocumentForm(this RouteHandlerBuilder builder) =>
        builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            operation.RequestBody = Multipart(
                "The PDF and its data.",
                (ReceiveDocumentForm.FilePart, Pdf($"The PDF to sign. {PdfRules}"), true),
                (ReceiveDocumentForm.DocumentPart, Json($"The document's data as JSON: {DocumentFields}", DocumentExample), true));
            return Task.CompletedTask;
        });

    /// <summary>
    /// POST /batches: the documents in "batch" and one part per PDF (ReceiveBatchForm). Part names are free, so two
    /// example ones let Swagger UI send up to two PDFs.
    /// </summary>
    public static RouteHandlerBuilder AcceptsBatchForm(this RouteHandlerBuilder builder) =>
        builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            operation.RequestBody = Multipart(
                $"The documents and their PDFs: up to {Batch.MaxDocuments} documents and "
                + $"{Batch.MaxRequestBytes / (1024 * 1024)} MB per request. The PDF parts can have any name: each document "
                + $"names its own in \"file\", and several documents can name the same one. This form shows two, "
                + $"{FirstBatchPart} and {SecondBatchPart}, which the example uses.",
                (ReceiveBatchForm.BatchPart, Json(
                    "{\"documents\": […]} as JSON. Each document has the fields of POST /documents (a template included) "
                    + "plus \"file\", the name of the part with its PDF.",
                    BatchExample), true),
                (FirstBatchPart, Pdf($"A PDF that a document names in \"file\". {PdfRules}"), false),
                (SecondBatchPart, Pdf("Another PDF, for a document that names it."), false));
            return Task.CompletedTask;
        });

    /// <summary>PATCH /documents/{id}: the fields DocumentPatchRequest reads, which binds the body by hand.</summary>
    public static RouteHandlerBuilder AcceptsDocumentPatch(this RouteHandlerBuilder builder) =>
        builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            var schema = new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Description = "Only the fields sent change; null clears an optional one. metadata is replaced whole.",
                Properties = new Dictionary<string, IOpenApiSchema>
                {
                    [DocumentPatchRequest.TitleField] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.String,
                        MaxLength = Document.TitleMaxLength,
                        Description = "Cannot be empty or null.",
                    },
                    [DocumentPatchRequest.DescriptionField] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.String | JsonSchemaType.Null,
                        MaxLength = Document.DescriptionMaxLength,
                    },
                    [DocumentPatchRequest.DocumentTypeField] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.String | JsonSchemaType.Null,
                        MaxLength = Document.DocumentTypeMaxLength,
                    },
                    [DocumentPatchRequest.MetadataField] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Object | JsonSchemaType.Null,
                        Description = $"The client's own data, up to {DocumentRequestValidator.MetadataMaxBytes} bytes.",
                    },
                },
            };

            // The binder reads JSON whatever the Content-Type, so both the plain one and RFC 7396's, which the usage guide uses.
            operation.RequestBody = new OpenApiRequestBody
            {
                Required = true,
                Content = new[] { "application/json", "application/merge-patch+json" }.ToDictionary(
                    mediaType => mediaType,
                    _ => new OpenApiMediaType
                    {
                        Schema = schema,
                        Example = JsonNode.Parse("""{"title": "Contrato laboral 2027", "description": null}"""),
                    }),
            };
            return Task.CompletedTask;
        });

    /// <summary>
    /// An example JSON body, so Swagger UI fills the request with valid values instead of "string" in every field.
    /// </summary>
    public static RouteHandlerBuilder WithJsonExample(this RouteHandlerBuilder builder, string json) =>
        builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            if (operation.RequestBody?.Content?.TryGetValue("application/json", out var content) == true)
            {
                content.Example = JsonNode.Parse(json);
            }

            return Task.CompletedTask;
        });

    /// <summary>A PDF download: binary content that Swagger UI offers to save.</summary>
    public static RouteHandlerBuilder ProducesPdf(this RouteHandlerBuilder builder) =>
        builder.Produces(StatusCodes.Status200OK, typeof(Stream), "application/pdf");

    /// <summary>The optional Idempotency-Key header of an operation that creates something, and its 422 (ADR 0015).</summary>
    public static RouteHandlerBuilder WithIdempotencyKey(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .AddOpenApiOperationTransformer((operation, _, _) =>
            {
                operation.Parameters ??= [];
                operation.Parameters.Add(new OpenApiParameter
                {
                    Name = IdempotencyKeyHeader.Name,
                    In = ParameterLocation.Header,
                    Description = "Optional but recommended: a new UUID per request. Repeating the request with the same "
                        + "key within 24 hours answers what the first one created instead of creating it again; the same "
                        + "key with a different request answers 422.",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
                });
                return Task.CompletedTask;
            });

    private static OpenApiRequestBody Multipart(string description, params (string Name, OpenApiSchema Schema, bool Required)[] parts) =>
        new()
        {
            Required = true,
            Description = description,
            Content = new Dictionary<string, OpenApiMediaType>
            {
                ["multipart/form-data"] = new()
                {
                    Schema = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Object,
                        Properties = parts.ToDictionary(part => part.Name, IOpenApiSchema (part) => part.Schema),
                        Required = parts.Where(part => part.Required).Select(part => part.Name).ToHashSet(),
                    },
                },
            },
        };

    private static string Compact(string json) => JsonNode.Parse(json)!.ToJsonString();

    private static OpenApiSchema Pdf(string description) =>
        new() { Type = JsonSchemaType.String, Format = "binary", Description = description };

    // A text part, not an object: a client sends it as a plain form field, which is how the API reads it.
    private static OpenApiSchema Json(string description, string example) =>
        new() { Type = JsonSchemaType.String, Description = description, Examples = [JsonValue.Create(example)] };
}
