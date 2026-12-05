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

    private sealed class FixedTenant(Guid? clientId) : ICurrentTenant
    {
        public Guid? ClientId => clientId;
    }
}
