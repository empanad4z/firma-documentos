using FirmaDocs.Application.Actors;
using FirmaDocs.Application.Clients;
using FirmaDocs.Application.Persistence;

namespace FirmaDocs.Application.Webhooks;

/// <summary>
/// PUT /webhook: the client registers or changes its notice URL, one per client. The first one gets a new secret,
/// which is kept when the URL changes (ADR 0020).
/// </summary>
public sealed class RegisterWebhook(IClientRepository clients, IUnitOfWork unitOfWork, ICurrentActor currentActor, TimeProvider time)
{
    /// <param name="url">A URL that <see cref="Domain.Clients.Client.IsValidWebhookUrl"/> accepts; the API checked it (400).</param>
    public async Task ExecuteAsync(Uri url, CancellationToken cancellationToken)
    {
        var client = await clients.FindAsync(currentActor.RequireClient().Id, cancellationToken)
            ?? throw new InvalidOperationException("The client behind the key does not exist.");

        client.SetWebhook(url, WebhookSecret.New(), time.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
