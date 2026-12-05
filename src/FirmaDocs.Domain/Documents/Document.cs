using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents.Events;

namespace FirmaDocs.Domain.Documents;

/// <summary>
/// A document to sign, with its signers. It is the only way to change their states: one method per operation of
/// docs/estados.md, which checks the rules before changing anything and records an event (ADR 0010).
/// </summary>
public sealed class Document
{
    public const int TitleMaxLength = 200;
    public const int DescriptionMaxLength = 2000;
    public const int DocumentTypeMaxLength = 100;
    public const int MaxSigners = 10;

    private readonly List<Signer> signers = [];
    private readonly List<DocumentEvent> events = [];

    // Used by EF Core when reading from the database.
    private Document()
    {
        Title = string.Empty;
        OriginalFile = null!;
    }

    private Document(
        Guid id,
        Guid clientId,
        DocumentDetails details,
        SigningOrder signingOrder,
        DateTimeOffset? expiresAt,
        DocumentFile originalFile,
        DateTimeOffset now)
    {
        Id = id;
        ClientId = clientId;
        Title = details.Title;
        Description = details.Description;
        DocumentType = details.DocumentType;
        Metadata = details.Metadata;
        SigningOrder = signingOrder;
        ExpiresAt = expiresAt;
        OriginalFile = originalFile;
        Status = DocumentStatus.Received;
        CreatedAt = now;
        UpdatedAt = now;
        Version = 1;
    }

    public Guid Id { get; private set; }

    /// <summary>Owner of the document. It always comes from the authenticated key (ADR 0008).</summary>
    public Guid ClientId { get; private set; }

    public string Title { get; private set; }

    public string? Description { get; private set; }

    public string? DocumentType { get; private set; }

    /// <summary>Free JSON object of the client, stored as jsonb: its content is kept, not its spacing or key order.</summary>
    public string? Metadata { get; private set; }

    public SigningOrder SigningOrder { get; private set; }

    /// <summary>After this moment nothing new starts: signers can no longer sign or reject (docs/estados.md, "Vencimiento").</summary>
    public DateTimeOffset? ExpiresAt { get; private set; }

    public DocumentStatus Status { get; private set; }

    /// <summary>Set when the document is FAILED.</summary>
    public FailureReason? FailureReason { get; private set; }

    /// <summary>The PDF the client sent. Every signature is applied to it (ADR 0013).</summary>
    public DocumentFile OriginalFile { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>
    /// Concurrency token: it grows with every change to the document or to any signer, so two operations that read
    /// the same state cannot both be saved (ADR 0010).
    /// </summary>
    public int Version { get; private set; }

    /// <summary>In no particular order; <see cref="Signer.Position"/> gives the signing order.</summary>
    public IReadOnlyList<Signer> Signers => signers;

    /// <summary>Changes not yet saved. Persistence translates them into history and outbox when saving, then clears them.</summary>
    public IReadOnlyList<DocumentEvent> Events => events;

    /// <summary>
    /// The client sends a document: it starts in RECEIVED and its signers in WAITING. The request's shape was
    /// already validated by the API (ADR 0011), so a broken rule here is a programming error.
    /// </summary>
    /// <param name="signers">In signing order: the first one signs first in a sequential flow.</param>
    public static Document Receive(
        Guid id,
        DocumentDetails details,
        SigningOrder signingOrder,
        DateTimeOffset? expiresAt,
        IReadOnlyList<NewSigner> signers,
        DocumentFile originalFile,
        Actor client,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(signers);
        ArgumentNullException.ThrowIfNull(originalFile);
        RequireActor(client, ActorType.Client);
        ArgumentException.ThrowIfNullOrWhiteSpace(details.Title);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(details.Title.Length, TitleMaxLength, nameof(details));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(details.Description?.Length ?? 0, DescriptionMaxLength, nameof(details));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(details.DocumentType?.Length ?? 0, DocumentTypeMaxLength, nameof(details));

        if (signers.Count is 0 or > MaxSigners)
        {
            throw new ArgumentException($"A document has between 1 and {MaxSigners} signers.", nameof(signers));
        }

        if (signers.DistinctBy(signer => signer.Rut).Count() != signers.Count)
        {
            throw new ArgumentException("A RUT cannot appear twice in the same document.", nameof(signers));
        }

        if (expiresAt <= now)
        {
            throw new ArgumentOutOfRangeException(nameof(expiresAt), "The expiration date must be in the future.");
        }

        var document = new Document(id, client.Id, details, signingOrder, expiresAt, originalFile, now);
        document.signers.AddRange(signers.Select((signer, index) => new Signer(id, client.Id, signer, index + 1, now)));
        document.events.Add(new DocumentReceived(id, client.Id, client, now));
        return document;
    }

    /// <summary>
    /// The PDF is valid: RECEIVED to IN_PROGRESS. In parallel every signer can act; in order, only the first one.
    /// </summary>
    public void Prepare(Actor actor, DateTimeOffset now)
    {
        RequireActor(actor, ActorType.System);
        RequireStatus(DocumentStatus.Received, "prepare");

        Status = DocumentStatus.InProgress;
        var enabled = SigningOrder == SigningOrder.Parallel ? signers : signers.Where(signer => signer.Position == 1);
        foreach (var signer in enabled)
        {
            signer.Enable();
        }

        Changed(new DocumentPrepared(Id, ClientId, actor, now));
    }

    /// <summary>Preparing failed: RECEIVED to FAILED, keeping the reason to tell whether support can retry.</summary>
    public void FailPreparation(FailureReason reason, Actor actor, DateTimeOffset now)
    {
        RequireActor(actor, ActorType.System);
        RequireStatus(DocumentStatus.Received, "fail the preparation of");

        Status = DocumentStatus.Failed;
        FailureReason = reason;
        Changed(new DocumentFailed(Id, ClientId, actor, now, DocumentStatus.Received, reason));
    }

    /// <summary>
    /// The client issues a token for a signer who can still act: the signer in WAITING or PENDING, the document in
    /// RECEIVED or IN_PROGRESS and before its expiration date. The new hash replaces the previous one (ADR 0016).
    /// </summary>
    /// <param name="tokenHash">SHA-256 of the token; the token itself never reaches the aggregate.</param>
    public void IssueSignerToken(Guid signerId, byte[] tokenHash, DateTimeOffset tokenExpiresAt, Actor actor, DateTimeOffset now)
    {
        RequireActor(actor, ActorType.Client);
        ArgumentNullException.ThrowIfNull(tokenHash);
        if (actor.Id != ClientId)
        {
            throw new ArgumentException("Only the document's client can issue its signers' tokens.", nameof(actor));
        }

        if (tokenHash.Length != Signer.TokenHashLength)
        {
            throw new ArgumentException("A token hash is a SHA-256.", nameof(tokenHash));
        }

        var signer = FindSigner(signerId)
            ?? throw new ArgumentException("The signer is not part of this document.", nameof(signerId));

        // When a document ends, the signers who did not act keep their state, so the document is checked too
        // (docs/estados.md, "Estados").
        if (Status is not (DocumentStatus.Received or DocumentStatus.InProgress))
        {
            throw new DomainException(
                DocumentErrorCodes.InvalidState,
                $"Cannot issue a signer token for a document in {Status}; it must be in {DocumentStatus.Received} or {DocumentStatus.InProgress}.");
        }

        if (signer.Status is not (SignerStatus.Waiting or SignerStatus.Pending))
        {
            throw new DomainException(
                DocumentErrorCodes.InvalidSignerState,
                $"Cannot issue a token for a signer in {signer.Status}; it must be in {SignerStatus.Waiting} or {SignerStatus.Pending}.");
        }

        RequireNotExpired(now, "issue a signer token for");

        signer.IssueToken(tokenHash, tokenExpiresAt);
        Changed(new SignerTokenIssued(Id, ClientId, actor, now, signer.Id, tokenExpiresAt));
    }

    public Signer? FindSigner(Guid signerId) => signers.SingleOrDefault(signer => signer.Id == signerId);

    public void ClearEvents() => events.Clear();

    private void Changed(DocumentEvent change)
    {
        Version++;
        UpdatedAt = change.OccurredAt;
        events.Add(change);
    }

    private void RequireStatus(DocumentStatus expected, string operation)
    {
        if (Status != expected)
        {
            throw new DomainException(
                DocumentErrorCodes.InvalidState,
                $"Cannot {operation} a document in {Status}; it must be in {expected}.");
        }
    }

    // Operations compare with the date, not with the state: until the periodic check marks the document EXPIRED,
    // it is still RECEIVED or IN_PROGRESS but accepts nothing new (docs/estados.md, "Vencimiento").
    private void RequireNotExpired(DateTimeOffset now, string operation)
    {
        if (ExpiresAt is { } expiresAt && now >= expiresAt)
        {
            throw new DomainException(
                DocumentErrorCodes.DocumentExpired,
                $"Cannot {operation} a document whose expiration date ({expiresAt:O}) has passed.");
        }
    }

    private static void RequireActor(Actor actor, ActorType expected)
    {
        if (actor.Type != expected)
        {
            throw new ArgumentException($"Only {expected} can do this, not {actor.Type}.", nameof(actor));
        }
    }
}
