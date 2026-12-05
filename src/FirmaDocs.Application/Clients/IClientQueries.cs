namespace FirmaDocs.Application.Clients;

/// <summary>Read-side queries over clients, for support (ADR 0009).</summary>
public interface IClientQueries
{
    Task<IReadOnlyList<ClientSummary>> ListAsync(CancellationToken cancellationToken);
}

public sealed record ClientSummary(Guid Id, string Name, DateTimeOffset CreatedAt);
