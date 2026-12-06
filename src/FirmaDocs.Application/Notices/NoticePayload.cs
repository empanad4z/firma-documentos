using System.Text.Json;
using System.Text.Json.Serialization;
using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Application.Notices;

/// <summary>
/// The body of a notice, as Standard Webhooks shapes it: {"type", "timestamp", "data"} (ADR 0020). A brief notice: the
/// document, its version and its states, with no personal data; the client asks for the detail if it needs it. Names
/// and enums as the API writes them.
/// </summary>
public static class NoticePayload
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) },
    };

    /// <param name="failureReason">Why the document is FAILED; null in any other state.</param>
    public static string StatusChanged(
        Guid documentId, int version, DocumentStatus previousStatus, DocumentStatus status, FailureReason? failureReason, DateTimeOffset occurredAt) =>
        Serialize(NoticeTypes.DocumentStatusChanged, occurredAt, new StatusChangedData(documentId, version, previousStatus, status, failureReason));

    public static string SignatureApplied(Guid documentId, int version, Guid signerId, DateTimeOffset occurredAt) =>
        Serialize(NoticeTypes.SignatureApplied, occurredAt, new SignatureAppliedData(documentId, version, signerId));

    // In UTC and to the microsecond, as PostgreSQL keeps the history's time, so both read the same.
    private static string Serialize<T>(string type, DateTimeOffset occurredAt, T data)
    {
        var ticks = occurredAt.UtcTicks;
        var timestamp = new DateTime(ticks - (ticks % TimeSpan.TicksPerMicrosecond), DateTimeKind.Utc);
        return JsonSerializer.Serialize(new Envelope<T>(type, timestamp, data), Options);
    }

    private sealed record Envelope<T>(string Type, DateTime Timestamp, T Data);

    private sealed record StatusChangedData(
        Guid DocumentId, int Version, DocumentStatus PreviousStatus, DocumentStatus Status, FailureReason? FailureReason);

    private sealed record SignatureAppliedData(Guid DocumentId, int Version, Guid SignerId);
}
