namespace FirmaDocs.Domain.Documents;

/// <summary>
/// A person who must sign a document. Part of the <see cref="Document"/> aggregate: its state changes only
/// through the document's methods, which keep a single concurrency version for both (ADR 0010).
/// </summary>
public sealed class Signer
{
    public const int NameMaxLength = 200;

    public const int RoleMaxLength = 100;

    public const int RejectionReasonMaxLength = 500;

    /// <summary>Length of a SHA-256 hash, the only form in which a signer token is stored (ADR 0007).</summary>
    public const int TokenHashLength = 32;

    // Used by EF Core when reading from the database.
    private Signer()
    {
        Rut = null!;
        Name = string.Empty;
        Email = null!;
    }

    /// <param name="status">WAITING when the document is received; a replacement takes the replaced signer's state.</param>
    internal Signer(
        Guid documentId,
        Guid clientId,
        NewSigner signer,
        int position,
        DateTimeOffset createdAt,
        SignerStatus status = SignerStatus.Waiting)
    {
        ArgumentNullException.ThrowIfNull(signer.Rut);
        ArgumentNullException.ThrowIfNull(signer.Email);
        ArgumentException.ThrowIfNullOrWhiteSpace(signer.Name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(signer.Name.Length, NameMaxLength, nameof(signer));
        if (signer.Role is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(signer.Role);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(signer.Role.Length, RoleMaxLength, nameof(signer));
        }

        Id = Guid.CreateVersion7(createdAt);
        DocumentId = documentId;
        ClientId = clientId;
        Rut = signer.Rut;
        Name = signer.Name;
        Email = signer.Email;
        Role = signer.Role;
        Position = position;
        Status = status;
    }

    public Guid Id { get; private set; }

    public Guid DocumentId { get; private set; }

    public Guid ClientId { get; private set; }

    public Rut Rut { get; private set; }

    public string Name { get; private set; }

    public Email Email { get; private set; }

    /// <summary>The signer's place in the flow, copied from the template or sent by the client; optional (ADR 0023).</summary>
    public string? Role { get; private set; }

    /// <summary>1 for the first signer. In a sequential flow it is the signing order; in parallel, only the listing order.</summary>
    public int Position { get; private set; }

    public SignerStatus Status { get; private set; }

    /// <summary>SHA-256 of the signer's current token, or null if none was issued. Only one token is active (ADR 0016).</summary>
    public byte[]? TokenHash { get; private set; }

    /// <summary>When the current token stops working, one day after it was issued by default (ADR 0016).</summary>
    public DateTimeOffset? TokenExpiresAt { get; private set; }

    /// <summary>When the signer signed. It is what counts for the expiration date (docs/estados.md, "Vencimiento").</summary>
    public DateTimeOffset? SignedAt { get; private set; }

    /// <summary>The provider's receipt, set when the signature is applied (ADR 0013).</summary>
    public string? SignatureReceipt { get; private set; }

    /// <summary>When the provider applied the signature.</summary>
    public DateTimeOffset? SignatureAppliedAt { get; private set; }

    /// <summary>Why the signer rejected the document.</summary>
    public string? RejectionReason { get; private set; }

    /// <summary>The signer who took this one's place, once it is REPLACED.</summary>
    public Guid? ReplacedById { get; private set; }

    /// <summary>WAITING to PENDING: the flow opened or, in a sequential flow, the previous signature was applied.</summary>
    internal void Enable() => Status = SignerStatus.Pending;

    /// <summary>Replaces the stored hash, so the previous token stops working at once.</summary>
    internal void IssueToken(byte[] tokenHash, DateTimeOffset expiresAt)
    {
        TokenHash = tokenHash;
        TokenExpiresAt = expiresAt;
    }

    /// <summary>PENDING to SIGNING.</summary>
    internal void StartSigning(DateTimeOffset signedAt)
    {
        Status = SignerStatus.Signing;
        SignedAt = signedAt;
    }

    /// <summary>SIGNING to SIGNED.</summary>
    internal void ApplySignature(SignatureReceipt receipt)
    {
        Status = SignerStatus.Signed;
        SignatureReceipt = receipt.Id;
        SignatureAppliedAt = receipt.IssuedAt;
    }

    /// <summary>PENDING to REJECTED.</summary>
    internal void Reject(string reason)
    {
        Status = SignerStatus.Rejected;
        RejectionReason = reason;
    }

    /// <summary>SIGNING to INTERRUPTED: the document was rejected or cancelled before the signature was applied.</summary>
    internal void Interrupt() => Status = SignerStatus.Interrupted;

    /// <summary>SIGNING to FAILED.</summary>
    internal void Fail() => Status = SignerStatus.Failed;

    /// <summary>
    /// WAITING or PENDING to REPLACED. The token hash is kept: the token still identifies the signer, who can no
    /// longer act with it (ADR 0016).
    /// </summary>
    internal void Replace(Guid replacementId)
    {
        Status = SignerStatus.Replaced;
        ReplacedById = replacementId;
    }

    /// <summary>FAILED to SIGNING: support retries the signature. When the signer signed still counts for the expiration.</summary>
    internal void RetrySigning() => Status = SignerStatus.Signing;
}
