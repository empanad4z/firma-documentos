namespace FirmaDocs.Application.Jobs;

/// <summary>
/// Work that a state change causes, saved in the same transaction as the change so neither exists without the
/// other (ADR 0004). A job is published by the dispatcher in the Redis queue and completed by the worker; a notice is
/// sent by the notifier to the client's URL (ADR 0021).
/// </summary>
public sealed class OutboxMessage
{
    public const int TypeMaxLength = 50;

    public const int LastErrorMaxLength = 200;

    // Used by EF Core when reading from the database.
    private OutboxMessage() => Type = string.Empty;

    private OutboxMessage(
        OutboxKind kind,
        string type,
        Guid clientId,
        Guid? documentId,
        Guid? batchId,
        Guid? signerId,
        string? payload,
        int attempt,
        string? traceId,
        DateTimeOffset createdAt)
    {
        Id = Guid.CreateVersion7(createdAt);
        Kind = kind;
        Type = type;
        ClientId = clientId;
        DocumentId = documentId;
        BatchId = batchId;
        SignerId = signerId;
        Payload = payload;
        Status = OutboxStatus.Pending;
        Attempt = attempt;
        AvailableAt = createdAt;
        TraceId = traceId;
        CreatedAt = createdAt;
    }

    /// <summary>The job's ID in the queue messages (ADR 0005), or the notice's in its webhook-id header (ADR 0020).</summary>
    public Guid Id { get; private set; }

    public OutboxKind Kind { get; private set; }

    public string Type { get; private set; }

    public Guid ClientId { get; private set; }

    /// <summary>The document the job or the notice is about; null for a notice about a whole batch.</summary>
    public Guid? DocumentId { get; private set; }

    /// <summary>The batch a batch.finished notice is about (ADR 0025); null for everything about a document.</summary>
    public Guid? BatchId { get; private set; }

    /// <summary>The signer whose signature the job applies; null for jobs about the whole document and for notices.</summary>
    public Guid? SignerId { get; private set; }

    /// <summary>A notice's body, kept as the exact text that is signed and sent on every attempt; null for jobs.</summary>
    public string? Payload { get; private set; }

    public OutboxStatus Status { get; private set; }

    /// <summary>
    /// A job's grows with each scheduled retry, and a queue message is processed only if it carries the current
    /// attempt. A notice's counts the attempts to send it.
    /// </summary>
    public int Attempt { get; private set; }

    /// <summary>The dispatcher publishes the job, or the notifier sends the notice, from this moment on.</summary>
    public DateTimeOffset AvailableAt { get; private set; }

    /// <summary>When the dispatcher published the job, or when the notice's last attempt started.</summary>
    public DateTimeOffset? SentAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    /// <summary>
    /// Why the last attempt to send a notice failed, or why it was discarded, without the URL or the secret. Null once
    /// delivered.
    /// </summary>
    public string? LastError { get; private set; }

    /// <summary>The trace of the request that caused the job, so the worker's logs can be followed back to it.</summary>
    public string? TraceId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static OutboxMessage Job(string type, Guid clientId, Guid documentId, string? traceId, DateTimeOffset createdAt, Guid? signerId = null) =>
        new(OutboxKind.Job, type, clientId, documentId, batchId: null, signerId, payload: null, attempt: 1, traceId, createdAt);

    /// <summary>
    /// A notice for the client (ADR 0020). It starts without attempts: the notifier counts one each time it reserves
    /// it (ADR 0021).
    /// </summary>
    public static OutboxMessage Notice(string type, Guid clientId, Guid documentId, string payload, string? traceId, DateTimeOffset createdAt) =>
        new(OutboxKind.Notice, type, clientId, documentId, batchId: null, signerId: null, payload, attempt: 0, traceId, createdAt);

    /// <summary>A notice about a whole batch, such as batch.finished (ADR 0025), sent like any other notice.</summary>
    public static OutboxMessage BatchNotice(string type, Guid clientId, Guid batchId, string payload, string? traceId, DateTimeOffset createdAt) =>
        new(OutboxKind.Notice, type, clientId, documentId: null, batchId, signerId: null, payload, attempt: 0, traceId, createdAt);

    /// <summary>The document a job is about: every job has one; only a batch notice does not (ADR 0025).</summary>
    public Guid RequireDocumentId() => DocumentId ?? throw new InvalidOperationException("A job is always about a document.");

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

    /// <summary>
    /// The notifier takes the notice for one attempt (ADR 0021): counts the attempt and moves its availability to
    /// <paramref name="until"/>, past the attempt's time limit. If the notifier stops before recording the result, the
    /// notice is available again from then on, with the same ID.
    /// </summary>
    public void Reserve(DateTimeOffset now, DateTimeOffset until)
    {
        Attempt++;
        SentAt = now;
        AvailableAt = until;
    }

    /// <summary>The attempt failed: the notice is sent again from <paramref name="availableAt"/> on (ADR 0020).</summary>
    public void RetryAt(DateTimeOffset availableAt, string error)
    {
        Status = OutboxStatus.Pending;
        AvailableAt = availableAt;
        LastError = Truncate(error);
    }

    /// <summary>Delivered or discarded: done, with why it was discarded, if it was.</summary>
    public void Complete(DateTimeOffset completedAt, string? note)
    {
        Complete(completedAt);
        LastError = note is null ? null : Truncate(note);
    }

    /// <summary>The notice is not sent again: it ran out of attempts or its destination is rejected (ADR 0022).</summary>
    public void GiveUp(DateTimeOffset now, string error)
    {
        Status = OutboxStatus.Failed;
        CompletedAt = now;
        LastError = Truncate(error);
    }

    /// <summary>
    /// A transient failure: the job waits until <paramref name="availableAt"/> and is published again with the next
    /// attempt, because Redis Streams cannot schedule deliveries (ADR 0005). A message of the previous attempt that
    /// is still around is skipped.
    /// </summary>
    public void Reschedule(DateTimeOffset availableAt)
    {
        Status = OutboxStatus.Pending;
        Attempt++;
        AvailableAt = availableAt;
        SentAt = null;
    }

    private static string Truncate(string error) => error.Length <= LastErrorMaxLength ? error : error[..LastErrorMaxLength];
}
