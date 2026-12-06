using System.ComponentModel;
using System.Text.Json;
using FirmaDocs.Api.Validation;
using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Listing;
using FirmaDocs.Domain.Documents;
using FluentValidation;

namespace FirmaDocs.Api.Documents;

/// <summary>
/// Query string of GET /documents, which GET /support/documents extends with clientId (requirement "5. Gestión de
/// documentos"). Every value is read as sent, so the validator can answer each wrong one by name (ADR 0011). Each
/// description is the parameter's in the OpenAPI document; on the properties, so GET /support/documents inherits them.
/// Signers are active ones, not REPLACED; emails are stored in lowercase; the cursor follows ADR 0019 and the batch,
/// ADR 0025.
/// </summary>
public record DocumentListRequest(
    [property: Description(
        "One or more states, repeated (status=FAILED&status=EXPIRED) or comma-separated (status=FAILED,EXPIRED): "
        + "RECEIVED, IN_PROGRESS, COMPLETED, REJECTED, CANCELLED, EXPIRED or FAILED.")]
    string[]? Status,
    [property: Description("Created at or after this moment: ISO 8601 with a time zone, e.g. " + DateTimeInput.Example + ".")]
    string? CreatedFrom,
    [property: Description("Created before this moment: ISO 8601 with a time zone.")]
    string? CreatedTo,
    [property: Description("Has an active signer with this RUT, with or without dots, e.g. 12.345.678-5.")]
    string? SignerRut,
    [property: Description("Has an active signer with this email, whatever its case.")]
    string? SignerEmail,
    [property: Description("Sent in this batch: the batch's id.")]
    string? BatchId,
    [property: Description("Page size, from 1 to 100; 20 by default.")]
    string? Limit,
    [property: Description("The previous page's nextCursor, sent with the same filters.")]
    string? Cursor,
    [property: Description("true to also answer how many documents match, in total.")]
    string? IncludeTotal)
{
    private static readonly Dictionary<string, DocumentStatus> StatusNames = Enum.GetValues<DocumentStatus>()
        .ToDictionary(status => JsonNamingPolicy.SnakeCaseUpper.ConvertName(status.ToString()), StringComparer.OrdinalIgnoreCase);

    internal static string StatusList => string.Join(", ", StatusNames.Keys);

    internal IEnumerable<string> StatusValues =>
        (Status ?? []).SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    internal static bool IsStatus(string value) => StatusNames.ContainsKey(value);

    /// <summary>The query of a request the validator accepted.</summary>
    public DocumentListQuery ToQuery() =>
        new(
            [.. StatusValues.Select(value => StatusNames[value]).Distinct()],
            DateTimeInput.TryParse(CreatedFrom, out var from) ? from : null,
            DateTimeInput.TryParse(CreatedTo, out var to) ? to : null,
            SignerRut is null ? null : Rut.Parse(SignerRut),
            SignerEmail is null ? null : Email.Parse(SignerEmail),
            BatchId is null ? null : Guid.Parse(BatchId),
            PageCursor.TryDecode(Cursor, out var cursor) ? cursor : null,
            int.TryParse(Limit, out var limit) ? limit : DocumentListQuery.DefaultLimit,
            bool.TryParse(IncludeTotal, out var includeTotal) && includeTotal);
}

internal sealed class DocumentListRequestValidator : AbstractValidator<DocumentListRequest>
{
    public DocumentListRequestValidator()
    {
        RuleFor(request => request.Status)
            .Must((request, _) => request.StatusValues.All(DocumentListRequest.IsStatus))
            .WithMessage($"'status' must be one or more of: {DocumentListRequest.StatusList}.");

        RuleFor(request => request.CreatedFrom)
            .Must(value => DateTimeInput.TryParse(value, out _))
            .WithMessage($"'createdFrom' must be an ISO 8601 date and time with a time zone, e.g. {DateTimeInput.Example}.")
            .When(request => request.CreatedFrom is not null);

        RuleFor(request => request.CreatedTo)
            .Must(value => DateTimeInput.TryParse(value, out _))
            .WithMessage($"'createdTo' must be an ISO 8601 date and time with a time zone, e.g. {DateTimeInput.Example}.")
            .Must((request, to) => !DateTimeInput.TryParse(request.CreatedFrom, out var from)
                || !DateTimeInput.TryParse(to, out var until)
                || from < until)
            .WithMessage("'createdTo' must be after 'createdFrom'.")
            .When(request => request.CreatedTo is not null);

        RuleFor(request => request.SignerRut)
            .Must(rut => Rut.TryParse(rut, out _))
            .WithMessage("'signerRut' must be a valid RUT, with its check digit, e.g. 12.345.678-5.")
            .When(request => request.SignerRut is not null);

        RuleFor(request => request.SignerEmail)
            .Must(email => Email.TryParse(email, out _))
            .WithMessage("'signerEmail' must be a valid email address.")
            .When(request => request.SignerEmail is not null);

        RuleFor(request => request.BatchId)
            .Must(batchId => Guid.TryParse(batchId, out _))
            .WithMessage("'batchId' must be a batch's id, a UUID.")
            .When(request => request.BatchId is not null);

        RuleFor(request => request.Limit)
            .Must(value => int.TryParse(value, out var limit) && limit is >= 1 and <= DocumentListQuery.MaxLimit)
            .WithMessage($"'limit' must be a number from 1 to {DocumentListQuery.MaxLimit}.")
            .When(request => request.Limit is not null);

        RuleFor(request => request.Cursor)
            .Must(cursor => PageCursor.TryDecode(cursor, out _))
            .WithMessage("'cursor' must be the nextCursor of a previous page, unchanged.")
            .When(request => request.Cursor is not null);

        RuleFor(request => request.IncludeTotal)
            .Must(value => bool.TryParse(value, out _))
            .WithMessage("'includeTotal' must be true or false.")
            .When(request => request.IncludeTotal is not null);
    }
}
