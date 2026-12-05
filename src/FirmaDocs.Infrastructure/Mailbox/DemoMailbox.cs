using FirmaDocs.Application.Mailbox;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Mailbox;

internal sealed class DemoMailbox(FirmaDocsDbContext dbContext) : IDemoMailbox
{
    public void Add(MailboxMessage message) => dbContext.MailboxMessages.Add(message);

    public async Task<IReadOnlyList<MailboxMessage>> ListAsync(string email, CancellationToken cancellationToken)
    {
        var address = email.Trim().ToLowerInvariant();
        return await dbContext.MailboxMessages
            .AsNoTracking()
            .Where(message => message.To.ToLower() == address)
            .OrderByDescending(message => message.SentAt)
            .ToListAsync(cancellationToken);
    }
}
