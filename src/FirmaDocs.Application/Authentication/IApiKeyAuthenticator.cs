using FirmaDocs.Domain.Actors;

namespace FirmaDocs.Application.Authentication;

/// <summary>Resolves an API key to its owner. Returns null for an unknown or revoked key (ADR 0007).</summary>
public interface IApiKeyAuthenticator
{
    Task<AuthenticatedActor?> AuthenticateAsync(string apiKey, CancellationToken cancellationToken);
}

public sealed record AuthenticatedActor(Actor Actor, string Name);
