using FirmaDocs.Application.Authentication;
using FirmaDocs.Application.Documents;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Authentication;

/// <summary>Looks up the token by its hash on every request, so a new token voids the previous one at once (ADR 0016).</summary>
internal sealed class SignerTokenAuthenticator(FirmaDocsDbContext dbContext) : ISignerTokenAuthenticator
{
    public async Task<AuthenticatedSigner?> AuthenticateAsync(string token, CancellationToken cancellationToken)
    {
        // A malformed token cannot exist in the database: reject it without a query.
        if (!SignerToken.IsWellFormed(token))
        {
            return null;
        }

        var hash = SignerToken.Hash(token);

        // No client is known yet: the token tells which one (ADR 0008, third case for skipping the filter).
        return await dbContext.Set<Signer>()
            .IgnoreQueryFilters([FirmaDocsDbContext.TenantFilter])
            .AsNoTracking()
            .Where(signer => signer.TokenHash == hash && signer.TokenExpiresAt != null)
            .Select(signer => new AuthenticatedSigner(signer.Id, signer.ClientId, signer.Name, signer.TokenExpiresAt!.Value))
            .SingleOrDefaultAsync(cancellationToken);
    }
}
