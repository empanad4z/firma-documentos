using FirmaDocs.Application.Clients;
using FirmaDocs.Domain.Clients;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Clients;

internal sealed class ClientRepository(FirmaDocsDbContext dbContext) : IClientRepository
{
    public Task<Client?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Clients.SingleOrDefaultAsync(client => client.Id == id, cancellationToken);
}
