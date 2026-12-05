using FirmaDocs.Application.Clients;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Clients;

internal sealed class ClientQueries(FirmaDocsDbContext dbContext) : IClientQueries
{
    public async Task<IReadOnlyList<ClientSummary>> ListAsync(CancellationToken cancellationToken) =>
        await dbContext.Clients
            .AsNoTracking()
            .OrderBy(client => client.Name)
            .Select(client => new ClientSummary(client.Id, client.Name, client.CreatedAt))
            .ToListAsync(cancellationToken);
}
