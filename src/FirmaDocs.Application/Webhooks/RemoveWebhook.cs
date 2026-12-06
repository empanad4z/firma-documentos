using FirmaDocs.Application.Actors;
using FirmaDocs.Application.Clients;
using FirmaDocs.Application.Persistence;

namespace FirmaDocs.Application.Webhooks;

/// <summary>
/// DELETE /webhook: the client stops receiving notices. The pending ones are discarded when their turn comes, and a
/// URL registered later gets a new secret (ADR 0020).
/// </summary>
public sealed class RemoveWebhook(IClientRepository clients, IUnitOfWork unitOfWork, ICurrentActor currentActor)
{
    public async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        var client = await clients.FindAsync(currentActor.RequireClient().Id, cancellationToken)
            ?? throw new InvalidOperationException("The client behind the key does not exist.");

        client.RemoveWebhook();
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
