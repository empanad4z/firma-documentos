using FirmaDocs.Application.Webhooks;

namespace FirmaDocs.Application.Clients;

/// <summary>Read-side queries over clients (ADR 0009).</summary>
public interface IClientQueries
{
    /// <summary>Every client, for support.</summary>
    Task<IReadOnlyList<ClientSummary>> ListAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The client's notice URL and secret, or null when it has none (ADR 0020). The API passes the client behind the key
    /// and the notifier the client of the notice, so no tenant filter is involved (ADR 0008).
    /// </summary>
    Task<ClientWebhook?> GetWebhookAsync(Guid clientId, CancellationToken cancellationToken);
}

public sealed record ClientSummary(Guid Id, string Name, DateTimeOffset CreatedAt);
