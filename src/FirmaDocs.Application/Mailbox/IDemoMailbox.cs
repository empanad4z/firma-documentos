namespace FirmaDocs.Application.Mailbox;

/// <summary>
/// Simulated mailbox: the emails a signer would receive, kept in a table because no real emails are sent
/// (ADR 0007, ADR 0016). Only for the demo: it shows tokens in clear.
/// </summary>
public interface IDemoMailbox
{
    /// <summary>Adds the message to the current operation; <see cref="Persistence.IUnitOfWork"/> saves it.</summary>
    void Add(MailboxMessage message);

    /// <summary>Messages sent to an address, newest first. The address is compared without case.</summary>
    Task<IReadOnlyList<MailboxMessage>> ListAsync(string email, CancellationToken cancellationToken);
}
