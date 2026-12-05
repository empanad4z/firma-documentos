using System.Text.Json;
using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Application.Documents;

/// <summary>Read-side queries over documents, with projections instead of the aggregate (ADR 0009).</summary>
public interface IDocumentQueries
{
    /// <summary>A document of the current client (ADR 0008) with its signers and history, or null.</summary>
    Task<DocumentView?> GetAsync(Guid id, CancellationToken cancellationToken);
}

public sealed record DocumentView(
    Guid Id,
    string Title,
    string? Description,
    string? DocumentType,
    JsonElement? Metadata,
    SigningOrder SigningOrder,
    DateTimeOffset? ExpiresAt,
    DocumentStatus Status,
    FailureReason? FailureReason,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<SignerView> Signers,
    IReadOnlyList<HistoryEntryView> History);

public sealed record SignerView(Guid Id, string Rut, string Name, string Email, int Position, SignerStatus Status);

/// <param name="ActorId">Null when the system did it.</param>
public sealed record HistoryEntryView(
    HistoryEvent Event,
    DocumentStatus? FromStatus,
    DocumentStatus? ToStatus,
    ActorType ActorType,
    Guid? ActorId,
    DateTimeOffset OccurredAt,
    FailureReason? FailureReason);
