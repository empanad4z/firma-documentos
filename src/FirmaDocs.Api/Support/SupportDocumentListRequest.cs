using System.ComponentModel;
using FirmaDocs.Api.Documents;
using FluentValidation;

namespace FirmaDocs.Api.Support;

/// <summary>
/// Query string of GET /support/documents: the client's listing filters plus clientId. It is read as sent too, so a
/// malformed one answers 400 naming it along with the other parameters, instead of failing to bind (ADR 0011).
/// </summary>
public sealed record SupportDocumentListRequest(
    string[]? Status,
    string? CreatedFrom,
    string? CreatedTo,
    string? SignerRut,
    string? SignerEmail,
    string? BatchId,
    string? Limit,
    string? Cursor,
    string? IncludeTotal,
    [property: Description("Only this client's documents, by its id; every client's when absent.")]
    string? ClientId)
    : DocumentListRequest(Status, CreatedFrom, CreatedTo, SignerRut, SignerEmail, BatchId, Limit, Cursor, IncludeTotal)
{
    /// <summary>The client of a request the validator accepted, or null for every client.</summary>
    public Guid? ToClientId() => ClientId is null ? null : Guid.Parse(ClientId);
}

internal sealed class SupportDocumentListRequestValidator : AbstractValidator<SupportDocumentListRequest>
{
    public SupportDocumentListRequestValidator()
    {
        Include(new DocumentListRequestValidator());

        RuleFor(request => request.ClientId)
            .Must(clientId => Guid.TryParse(clientId, out _))
            .WithMessage("'clientId' must be a client's id, a UUID.")
            .When(request => request.ClientId is not null);
    }
}
