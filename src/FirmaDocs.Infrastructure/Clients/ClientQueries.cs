using FirmaDocs.Application.Clients;
using FirmaDocs.Application.Webhooks;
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

    public async Task<ClientWebhook?> GetWebhookAsync(Guid clientId, CancellationToken cancellationToken)
    {
        var client = await dbContext.Clients
            .AsNoTracking()
            .Where(client => client.Id == clientId && client.WebhookUrl != null)
            .Select(client => new { client.WebhookUrl, client.WebhookSecret, client.WebhookUpdatedAt })
            .SingleOrDefaultAsync(cancellationToken);

        return client is null ? null : new ClientWebhook(client.WebhookUrl!, client.WebhookSecret!, client.WebhookUpdatedAt!.Value);
    }
}
