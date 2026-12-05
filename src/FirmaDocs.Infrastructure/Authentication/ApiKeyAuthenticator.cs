using FirmaDocs.Application.Authentication;
using FirmaDocs.Domain.Actors;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Authentication;

/// <summary>Looks up the key by its hash on every request, without a cache, so a revocation applies at once (ADR 0007).</summary>
internal sealed class ApiKeyAuthenticator(FirmaDocsDbContext dbContext) : IApiKeyAuthenticator
{
    public async Task<AuthenticatedActor?> AuthenticateAsync(string apiKey, CancellationToken cancellationToken)
    {
        // A malformed key cannot exist in the database: reject it without a query.
        if (!ApiKeyFormat.IsWellFormed(apiKey))
        {
            return null;
        }

        var hash = ApiKeyHasher.Hash(apiKey);
        var owner = await dbContext.ApiKeys
            .AsNoTracking()
            .Where(key => key.KeyHash == hash && key.RevokedAt == null)
            .Select(key => new
            {
                key.ClientId,
                key.SupportAgentId,
                ClientName = dbContext.Clients.Where(client => client.Id == key.ClientId).Select(client => client.Name).FirstOrDefault(),
                AgentName = dbContext.SupportAgents.Where(agent => agent.Id == key.SupportAgentId).Select(agent => agent.Name).FirstOrDefault(),
            })
            .SingleOrDefaultAsync(cancellationToken);

        return owner switch
        {
            { ClientId: { } clientId, ClientName: { } name } => new AuthenticatedActor(new Actor(ActorType.Client, clientId), name),
            { SupportAgentId: { } agentId, AgentName: { } name } => new AuthenticatedActor(new Actor(ActorType.Support, agentId), name),
            _ => null,
        };
    }
}
