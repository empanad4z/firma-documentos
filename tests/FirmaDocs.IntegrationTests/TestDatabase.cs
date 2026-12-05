using FirmaDocs.Application.Tenancy;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.IntegrationTests;

/// <summary>Opens a context on a test database as a given client sees it, or as nobody when the tenant is null.</summary>
internal static class TestDatabase
{
    public static FirmaDocsDbContext Open(string connectionString, Guid? tenant)
    {
        var options = new DbContextOptionsBuilder<FirmaDocsDbContext>();
        FirmaDocsDbContext.Configure(options, connectionString);
        return new FirmaDocsDbContext(options.Options, new FixedTenant(tenant));
    }

    /// <summary>Plain SQL ignores the tenant filter.</summary>
    public static Task<int> CountAsync(FirmaDocsDbContext db, FormattableString sql) =>
        db.Database.SqlQuery<int>(sql).SingleAsync(TestContext.Current.CancellationToken);

    /// <summary>
    /// Returns once some session of the test database waits for a lock, which shows that <paramref name="watched"/>
    /// reached the row another transaction holds. Fails if the task ends first or nothing waits within 10 seconds.
    /// </summary>
    public static async Task WaitForLockWaitAsync(string connectionString, Task watched)
    {
        await using var db = Open(connectionString, tenant: null);
        var deadline = DateTime.UtcNow + Races.Timeout;
        while (await CountAsync(db, $"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'") == 0)
        {
            if (watched.IsCompleted)
            {
                await watched;
                Assert.Fail("The operation finished without waiting for the lock.");
            }

            Assert.True(DateTime.UtcNow < deadline, "The operation never waited for the lock.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    private sealed class FixedTenant(Guid? clientId) : ICurrentTenant
    {
        public Guid? ClientId => clientId;
    }
}
