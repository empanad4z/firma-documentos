using System.Buffers.Text;
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace FirmaDocs.Application.Listing;

/// <summary>A page of a listing (ADR 0019).</summary>
/// <param name="NextCursor">Asks for the next page; null on the last one.</param>
/// <param name="Total">How many items match the filters, only when asked for: a snapshot of that moment.</param>
public sealed record Page<T>(
    IReadOnlyList<T> Items,
    string? NextCursor,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Total);

/// <summary>
/// Where a page ends: the creation moment and the id of its last item, opaque to the client (ADR 0019). The id
/// breaks ties between items created in the same instant. Every listing goes newest first by (created_at, id).
/// </summary>
public readonly record struct PageCursor(DateTimeOffset CreatedAt, Guid Id)
{
    /// <summary>Items per page when the request does not say.</summary>
    public const int DefaultLimit = 20;

    /// <summary>The most items a page can have.</summary>
    public const int MaxLimit = 100;

    private const char Separator = '|';

    public string Encode() =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes(
            $"{CreatedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)}{Separator}{Id:N}"));

    /// <returns>False when the value is not a cursor this API wrote (400).</returns>
    public static bool TryDecode(string? value, out PageCursor cursor)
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

        cursor = new PageCursor(createdAt, id);
        return true;
    }
}
