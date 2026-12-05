using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Application.Mailbox;

/// <summary>
/// An email the signer would receive with the token to sign. It is the only place where a token is stored in clear,
/// so it is stored only when the mailbox is enabled, which only the demo does (ADR 0007).
/// </summary>
public sealed class MailboxMessage
{
    // Used by EF Core when reading from the database.
    private MailboxMessage()
    {
        To = string.Empty;
        SignerName = string.Empty;
        DocumentTitle = string.Empty;
        Token = string.Empty;
    }

    private MailboxMessage(Document document, Signer signer, string token, DateTimeOffset tokenExpiresAt, DateTimeOffset sentAt)
    {
        Id = Guid.CreateVersion7(sentAt);
        ClientId = document.ClientId;
        DocumentId = document.Id;
        SignerId = signer.Id;
        To = signer.Email.Value;
        SignerName = signer.Name;
        DocumentTitle = document.Title;
        Token = token;
        TokenExpiresAt = tokenExpiresAt;
        SentAt = sentAt;
    }

    public Guid Id { get; private set; }

    public Guid ClientId { get; private set; }

    public Guid DocumentId { get; private set; }

    public Guid SignerId { get; private set; }

    public string To { get; private set; }

    public string SignerName { get; private set; }

    public string DocumentTitle { get; private set; }

    /// <summary>The signer token in clear, as the email would carry it.</summary>
    public string Token { get; private set; }

    public DateTimeOffset TokenExpiresAt { get; private set; }

    public DateTimeOffset SentAt { get; private set; }

    public static MailboxMessage SignerInvitation(
        Document document,
        Signer signer,
        string token,
        DateTimeOffset tokenExpiresAt,
        DateTimeOffset sentAt) =>
        new(document, signer, token, tokenExpiresAt, sentAt);
}
