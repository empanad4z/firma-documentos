using System.Buffers.Text;
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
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
/// <param name="After">The last document of the previous page; null for the first page.</param>
/// <param name="IncludeTotal">Also count the documents that match the filters, with one more query.</param>
public sealed record DocumentListQuery(
    IReadOnlyList<DocumentStatus> Statuses,
    DateTimeOffset? CreatedFrom,
    DateTimeOffset? CreatedTo,
    Rut? SignerRut,
    Email? SignerEmail,
    DocumentCursor? After,
    int Limit,
    bool IncludeTotal)
{
    public const int DefaultLimit = 20;
    public const int MaxLimit = 100;
}

/// <summary>A page of a listing (ADR 0019).</summary>
/// <param name="NextCursor">Asks for the next page; null on the last one.</param>
/// <param name="Total">How many documents match the filters, only when asked for: a snapshot of that moment.</param>
public sealed record DocumentPage<T>(
    IReadOnlyList<T> Items,
    string? NextCursor,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Total);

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

public sealed record SignerSummary(Guid Id, string Rut, string Name, string Email, int Position, SignerStatus Status);

/// <summary>
/// Where a page ends: the creation moment and the id of its last document, opaque to the client (ADR 0019). The id
/// breaks ties between documents created in the same instant.
/// </summary>
public readonly record struct DocumentCursor(DateTimeOffset CreatedAt, Guid Id)
{
    private const char Separator = '|';

    public static DocumentCursor Of(DocumentSummary document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new(document.CreatedAt, document.Id);
    }

    public string Encode() =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes(
            $"{CreatedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)}{Separator}{Id:N}"));

    /// <returns>False when the value is not a cursor this API wrote (400).</returns>
    public static bool TryDecode(string? value, out DocumentCursor cursor)
    {
        cursor = default;
        if (string.IsNullOrEmpty(value) || value.Length > 100)
        {
            return false;
        }

        var bytes = new byte[Base64Url.GetMaxDecodedLength(value.Length)];
        if (Base64Url.DecodeFromChars(value, bytes, out _, out var written) != System.Buffers.OperationStatus.Done)
        {
            return false;
        }

        var parts = Encoding.UTF8.GetString(bytes, 0, written).Split(Separator);
        if (parts.Length != 2
            || !DateTimeOffset.TryParseExact(parts[0], "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var createdAt)
            || !Guid.TryParseExact(parts[1], "N", out var id))
        {
            return false;
        }

        cursor = new DocumentCursor(createdAt, id);
        return true;
    }
}
