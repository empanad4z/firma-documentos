using FirmaDocs.Application.Jobs;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Jobs;

internal sealed class Outbox(FirmaDocsDbContext dbContext) : IOutbox
{
    public Task<OutboxMessage?> FindAsync(Guid jobId, CancellationToken cancellationToken) =>
        dbContext.OutboxMessages.SingleOrDefaultAsync(message => message.Id == jobId, cancellationToken);

    public void Add(OutboxMessage message) => dbContext.OutboxMessages.Add(message);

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

    // Each client's due notices are numbered by age (row_number), and a notice qualifies while its number plus the
    // client's sends in progress stays within the limit (ADR 0021). FOR UPDATE does not allow a window function at its
    // own level, so the numbering goes in a subquery. The outer query repeats the conditions: if another notifier
    // reserves a row between this query's snapshot and its lock, PostgreSQL checks them again on the row's new version
    // and skips it, instead of sending the notice twice. Rows another notifier is reserving at that moment still count
    // in the numbering and the LIMIT, so a pass may take fewer than it could; the next one, a second later, takes them.
    public async Task<IReadOnlyList<OutboxMessage>> LockDueNoticesAsync(
        DateTimeOffset now,
        int count,
        IReadOnlyDictionary<Guid, int> sendingByClient,
        int perClient,
        CancellationToken cancellationToken)
    {
        var clientIds = sendingByClient.Keys.ToArray();
        var sending = clientIds.Select(clientId => sendingByClient[clientId]).ToArray();

        return await dbContext.OutboxMessages
            .FromSql($"""
                SELECT * FROM outbox_messages
                WHERE kind = 'Notice' AND status = 'Pending' AND available_at <= {now}
                  AND id IN (
                      SELECT ranked.id
                      FROM (
                          SELECT notice.id,
                                 notice.available_at,
                                 row_number() OVER (PARTITION BY notice.client_id ORDER BY notice.available_at, notice.id) AS position,
                                 coalesce(sending.in_progress, 0) AS in_progress
                          FROM outbox_messages notice
                          LEFT JOIN unnest({clientIds}, {sending}) AS sending (client_id, in_progress)
                              ON sending.client_id = notice.client_id
                          WHERE notice.kind = 'Notice' AND notice.status = 'Pending' AND notice.available_at <= {now}
                      ) ranked
                      WHERE ranked.position + ranked.in_progress <= {perClient}
                      ORDER BY ranked.available_at, ranked.id
                      LIMIT {count})
                ORDER BY available_at, id
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);
    }

    public Task<int> DeleteCompletedBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        dbContext.OutboxMessages
            .Where(message => message.Status == OutboxStatus.Completed && message.CompletedAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken);

    public Task<int> DeleteFailedBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        dbContext.OutboxMessages
            .Where(message => message.Status == OutboxStatus.Failed && message.CompletedAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken);
}
