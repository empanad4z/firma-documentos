namespace FirmaDocs.Application.Authentication;

/// <summary>
/// Resolves a signer token to its signer (ADR 0007). Returns null for an unknown token or one voided by a newer one;
/// the caller checks the expiration, so an expired token can be told apart (ADR 0016).
/// </summary>
public interface ISignerTokenAuthenticator
{
    Task<AuthenticatedSigner?> AuthenticateAsync(string token, CancellationToken cancellationToken);
}

/// <param name="ClientId">The client of the signer's document: from here on, the signer works only on its data (ADR 0008).</param>
public sealed record AuthenticatedSigner(Guid SignerId, Guid ClientId, string Name, DateTimeOffset ExpiresAt);
