using FirmaDocs.Application.Mailbox;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FirmaDocs.Infrastructure.Mailbox;

/// <summary>
/// The simulated mailbox in a table. It stores tokens in clear, so it writes nothing unless DemoMailbox:Enabled is
/// true: outside the demo no token is ever stored in clear (ADR 0007).
/// </summary>
internal sealed class DemoMailbox(FirmaDocsDbContext dbContext, IOptions<DemoMailboxOptions> options) : IDemoMailbox
{
    public void Add(MailboxMessage message)
    {
        if (options.Value.Enabled)
        {
            dbContext.MailboxMessages.Add(message);
        }
    }

    public async Task<IReadOnlyList<MailboxMessage>> ListAsync(string email, CancellationToken cancellationToken)
    {
        // Signer emails are stored in lowercase (Email), so only the query needs it.
        var address = email.Trim().ToLowerInvariant();
        return await dbContext.MailboxMessages
            .AsNoTracking()
            .Where(message => message.To == address)
            .OrderByDescending(message => message.SentAt)
            .ToListAsync(cancellationToken);
    }
}
