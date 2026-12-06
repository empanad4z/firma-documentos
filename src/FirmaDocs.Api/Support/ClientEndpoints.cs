using FirmaDocs.Application.Clients;

namespace FirmaDocs.Api.Support;

public static class ClientEndpoints
{
    /// <summary>GET /support/clients: every client of the platform. Support only, through the group's policy.</summary>
    public static RouteGroupBuilder MapClientEndpoints(this RouteGroupBuilder support)
    {
        support.MapGet("/clients", async (IClientQueries clients, CancellationToken cancellationToken) =>
                Results.Ok(await clients.ListAsync(cancellationToken)))
            .WithName("ListClients")
            .WithSummary("List every client")
            .Produces<IReadOnlyList<ClientSummary>>();

        return support;
    }
}
