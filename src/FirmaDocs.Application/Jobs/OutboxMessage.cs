namespace FirmaDocs.Application.Jobs;

/// <summary>
/// Work that a state change causes, saved in the same transaction as the change so neither exists without the
/// other (ADR 0004). The dispatcher publishes it in the Redis queue and the worker marks it completed.
/// </summary>
public sealed class OutboxMessage
{
    public const int TypeMaxLength = 50;

    // Used by EF Core when reading from the database.
    private OutboxMessage() => Type = string.Empty;

    private OutboxMessage(string type, Guid clientId, Guid documentId, string? traceId, DateTimeOffset createdAt)
    {
        Id = Guid.CreateVersion7(createdAt);
        Type = type;
        ClientId = clientId;
        DocumentId = documentId;
        Status = OutboxStatus.Pending;
        Attempt = 1;
        AvailableAt = createdAt;
        TraceId = traceId;
        CreatedAt = createdAt;
    }

    /// <summary>The job's ID in the queue messages (ADR 0005).</summary>
    public Guid Id { get; private set; }

    public string Type { get; private set; }

    public Guid ClientId { get; private set; }

    public Guid DocumentId { get; private set; }

    public OutboxStatus Status { get; private set; }

    /// <summary>Grows with each scheduled retry. A queue message is processed only if it carries the current attempt.</summary>
    public int Attempt { get; private set; }

    /// <summary>The dispatcher publishes the message from this moment on.</summary>
    public DateTimeOffset AvailableAt { get; private set; }

    public DateTimeOffset? SentAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    /// <summary>The trace of the request that caused the job, so the worker's logs can be followed back to it.</summary>
    public string? TraceId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static OutboxMessage Job(string type, Guid clientId, Guid documentId, string? traceId, DateTimeOffset createdAt) =>
        new(type, clientId, documentId, traceId, createdAt);

    /// <summary>Published in the queue; the worker completes it.</summary>
    public void MarkSent(DateTimeOffset sentAt)
    {
        Status = OutboxStatus.Sent;
        SentAt = sentAt;
    }

    public void Complete(DateTimeOffset completedAt)
    {
        Status = OutboxStatus.Completed;
        CompletedAt = completedAt;
    }
}
