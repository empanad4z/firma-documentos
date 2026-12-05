using FirmaDocs.Application.Jobs;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Jobs;

internal sealed class Outbox(FirmaDocsDbContext dbContext) : IOutbox
{
    public Task<OutboxMessage?> FindAsync(Guid jobId, CancellationToken cancellationToken) =>
        dbContext.OutboxMessages.SingleOrDefaultAsync(message => message.Id == jobId, cancellationToken);
}
