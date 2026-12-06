using System.Text.Json.Serialization;
using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Listing;

namespace FirmaDocs.Application.Support;

/// <summary>
/// Support sees the documents of every client, deleted ones included (ADR 0008, first case for skipping the filter),
/// to review what there is, in which state and who is still missing.
/// </summary>
public interface ISupportDocumentQueries
{
    Task<SupportDocumentView?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <param name="clientId">Only this client's documents; null for every client.</param>
    Task<Page<SupportDocumentSummary>> ListAsync(DocumentListQuery query, Guid? clientId, CancellationToken cancellationToken);
}

public sealed record SupportDocumentView : DocumentView
{
    public SupportDocumentView(DocumentView document, Guid clientId, DateTimeOffset? deletedAt)
        : base(document)
    {
        ClientId = clientId;
        DeletedAt = deletedAt;
    }

    [JsonPropertyOrder(-1)]
    public Guid ClientId { get; init; }

    /// <summary>When the client deleted it; the client no longer sees it.</summary>
    public DateTimeOffset? DeletedAt { get; init; }
}

public sealed record SupportDocumentSummary : DocumentSummary
{
    public SupportDocumentSummary(DocumentSummary document, Guid clientId, DateTimeOffset? deletedAt)
        : base(document)
    {
        ClientId = clientId;
        DeletedAt = deletedAt;
    }

    [JsonPropertyOrder(-1)]
    public Guid ClientId { get; init; }

    public DateTimeOffset? DeletedAt { get; init; }
}
