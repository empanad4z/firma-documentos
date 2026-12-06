using FirmaDocs.Domain.Actors;

namespace FirmaDocs.Domain.Batches;

/// <summary>
/// Documents a client sent in one request (ADR 0024). The batch only keeps what never changes: its progress is
/// counted from its documents when read, so no document operation writes it (ADR 0025).
/// </summary>
public sealed class Batch
{
    /// <summary>The most documents in one batch, valid or not: one page of a listing (ADR 0019).</summary>
    public const int MaxDocuments = 100;

    /// <summary>The largest batch request, PDFs and data together.</summary>
    public const long MaxRequestBytes = 50 * 1024 * 1024;

    // Used by EF Core when reading from the database.
    private Batch()
    {
    }

    private Batch(Guid id, Guid clientId, int documentCount, int invalidCount, DateTimeOffset now)
    {
        Id = id;
        ClientId = clientId;
        DocumentCount = documentCount;
        InvalidCount = invalidCount;
        CreatedAt = now;
    }

    public Guid Id { get; private set; }

    /// <summary>Owner of the batch. It always comes from the authenticated key (ADR 0008).</summary>
    public Guid ClientId { get; private set; }

    /// <summary>The documents created with the batch.</summary>
    public int DocumentCount { get; private set; }

    /// <summary>The documents of the request that were not created, because their data was not valid (ADR 0024).</summary>
    public int InvalidCount { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>
    /// When the dispatcher found every document settled and recorded the batch.finished notice; null before. It is the
    /// concurrency token, so the notice is recorded once (ADR 0025).
    /// </summary>
    public DateTimeOffset? FinishedAt { get; private set; }

    /// <summary>
    /// The client sends a batch with at least one valid document; a batch with none is not created (ADR 0024).
    /// </summary>
    public static Batch Receive(Guid id, Actor client, int documentCount, int invalidCount, DateTimeOffset now)
    {
        if (client.Type != ActorType.Client)
        {
            throw new ArgumentException("Only a client sends batches.", nameof(client));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(documentCount, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(invalidCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(documentCount + invalidCount, MaxDocuments, nameof(documentCount));

        return new Batch(id, client.Id, documentCount, invalidCount, now);
    }

    /// <summary>
    /// The dispatcher found every document of the batch settled (ADR 0025). Called once per batch: a batch that
    /// finished never opens again, since a settled document stays settled and a batch gets no new documents.
    /// </summary>
    public void Finish(DateTimeOffset now)
    {
        if (FinishedAt is not null)
        {
            throw new InvalidOperationException("The batch already finished.");
        }

        FinishedAt = now;
    }
}
