using FirmaDocs.Application.Listing;
using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Application.Documents;

/// <summary>
/// A listing's filters and page (requirement "5. Gestión de documentos"). Pages go by cursor, newest first: a cursor
/// is valid only with the same filters (ADR 0019).
/// </summary>
/// <param name="Statuses">Any of these states; empty for every state.</param>
/// <param name="CreatedFrom">Created at or after this moment.</param>
/// <param name="CreatedTo">Created before this moment.</param>
/// <param name="SignerRut">Has an active signer (not REPLACED) with this RUT.</param>
/// <param name="SignerEmail">Has an active signer with this email, whatever its case (emails are stored in lowercase).</param>
/// <param name="BatchId">Sent in this batch (ADR 0025).</param>
/// <param name="After">The last document of the previous page; null for the first page.</param>
/// <param name="IncludeTotal">Also count the documents that match the filters, with one more query.</param>
public sealed record DocumentListQuery(
    IReadOnlyList<DocumentStatus> Statuses,
    DateTimeOffset? CreatedFrom,
    DateTimeOffset? CreatedTo,
    Rut? SignerRut,
    Email? SignerEmail,
    Guid? BatchId,
    PageCursor? After,
    int Limit,
    bool IncludeTotal)
{
    public const int DefaultLimit = PageCursor.DefaultLimit;
    public const int MaxLimit = PageCursor.MaxLimit;
}

/// <summary>
/// A document in a listing, with its active signers, to see who is still missing (requirement "El problema"). Not
/// sealed: support's listing adds the client and the deletion mark.
/// </summary>
public record DocumentSummary(
    Guid Id,
    string Title,
    string? DocumentType,
    DocumentStatus Status,
    FailureReason? FailureReason,
    SigningOrder SigningOrder,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<SignerSummary> Signers);

public sealed record SignerSummary(Guid Id, string Rut, string Name, string Email, string? Role, int Position, SignerStatus Status);
