using FirmaDocs.Application.Housekeeping;
using FirmaDocs.Application.Jobs;
using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Infrastructure.Persistence.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FirmaDocs.IntegrationTests.Jobs;

// ADR 0004: the dispatcher removes the jobs completed more than a day ago, never a pending one.
// ADR 0015: it removes the expired idempotency keys and keeps the ones still in their 24 hours.
public sealed class HousekeepingTests(PostgresFixture postgres) : IAsyncLifetime
{
    private string connectionString = string.Empty;
    private ServiceProvider services = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        connectionString = postgres.NewConnectionString("housekeeping");
        DemoKeys.New().MigrateAndSeed(connectionString);
        services = JobServices.Build(connectionString, configure: s => s.AddScoped<RemoveExpiredRecords>());
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await services.DisposeAsync();

    [Fact]
    public async Task Removes_only_the_jobs_completed_more_than_a_day_ago()
    {
        var old = await JobOfANewDocument();
        var recent = await JobOfANewDocument();
        var pending = await JobOfANewDocument();
        await using (var db = TestDatabase.Open(connectionString, tenant: null))
        {
            await db.Database.ExecuteSqlAsync($"UPDATE outbox_messages SET status = 'Completed', completed_at = now() - interval '25 hours' WHERE id = {old}", Cancellation);
            await db.Database.ExecuteSqlAsync($"UPDATE outbox_messages SET status = 'Completed', completed_at = now() - interval '23 hours' WHERE id = {recent}", Cancellation);
            await db.Database.ExecuteSqlAsync($"UPDATE outbox_messages SET available_at = now() - interval '3 days' WHERE id = {pending}", Cancellation);
        }

        var (jobs, _) = await RemoveExpiredRecords();

        Assert.Equal(1, jobs);
        await using var check = TestDatabase.Open(connectionString, tenant: null);
        var remaining = await check.OutboxMessages.Select(job => job.Id).ToListAsync(Cancellation);
        Assert.Equal(new[] { recent, pending }.Order(), remaining.Order());
    }

    [Fact]
    public async Task Removes_only_the_expired_idempotency_keys()
    {
        Guid expired = Guid.NewGuid(), current = Guid.NewGuid();
        await using (var db = TestDatabase.Open(connectionString, tenant: null))
        {
            foreach (var (key, expiresIn) in new[] { (expired, "-1 minute"), (current, "23 hours") })
            {
                await db.Database.ExecuteSqlAsync(
                    $$"""
                    INSERT INTO idempotency_keys (client_id, key, operation, fingerprint, response, created_at, expires_at)
                    VALUES ({{DemoData.ClientAId}}, {{key}}, 'documents.receive', repeat('a', 64), '{}', now(), now() + {{expiresIn}}::interval)
                    """,
                    Cancellation);
            }
        }

        var (_, keys) = await RemoveExpiredRecords();

        Assert.Equal(1, keys);
        await using var check = TestDatabase.Open(connectionString, tenant: null);
        Assert.Equal(current, Assert.Single(await check.IdempotencyKeys.Select(record => record.Key).ToListAsync(Cancellation)));
    }

    private async Task<(int Jobs, int IdempotencyKeys)> RemoveExpiredRecords()
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<RemoveExpiredRecords>().ExecuteAsync(Cancellation);
    }

    private async Task<Guid> JobOfANewDocument()
    {
        var document = Document.Receive(
            Guid.CreateVersion7(),
            new DocumentDetails("Contrato", null, null, null),
            SigningOrder.Parallel,
            expiresAt: null,
            [new NewSigner(Rut.Parse("12.345.678-5"), "Ana Pérez", Email.Parse("ana@example.com"))],
            new DocumentFile(Guid.CreateVersion7(), new string('a', DocumentFile.Sha256Length), 1024),
            new Actor(ActorType.Client, DemoData.ClientAId),
            DateTimeOffset.UtcNow);

        await using var db = TestDatabase.Open(connectionString, DemoData.ClientAId);
        db.Documents.Add(document);
        await db.SaveChangesAsync(Cancellation);
        return (await JobServices.JobOfAsync(connectionString, document.Id)).Id;
    }
}
