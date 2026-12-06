using FirmaDocs.Application.Jobs;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Jobs;

internal sealed class Outbox(FirmaDocsDbContext dbContext) : IOutbox
{
    public Task<OutboxMessage?> FindAsync(Guid jobId, CancellationToken cancellationToken) =>
        dbContext.OutboxMessages.SingleOrDefaultAsync(message => message.Id == jobId, cancellationToken);

    // The outbox is internal and serves every client, so this SQL has no client filter (ADR 0008 covers client data).
    public async Task<IReadOnlyList<OutboxMessage>> LockDueJobsAsync(DateTimeOffset now, int count, CancellationToken cancellationToken) =>
        await dbContext.OutboxMessages
            .FromSql($"""
                SELECT * FROM outbox_messages
                WHERE kind = 'Job' AND status = 'Pending' AND available_at <= {now}
                ORDER BY available_at
                LIMIT {count}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

    public Task<int> DeleteCompletedBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        dbContext.OutboxMessages
            .Where(message => message.Status == OutboxStatus.Completed && message.CompletedAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken);
}
