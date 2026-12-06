using FirmaDocs.Application.Signing;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Documents;

internal sealed class SignerQueries(FirmaDocsDbContext dbContext) : ISignerQueries
{
    // The current client is the one of the signer's document, so the tenant filter applies (ADR 0008).
    public async Task<SignerDocumentView?> GetDocumentAsync(Guid signerId, CancellationToken cancellationToken)
    {
        var found = await dbContext.Documents
            .AsNoTracking()
            .SelectMany(document => document.Signers.Where(signer => signer.Id == signerId), (document, signer) => new
            {
                document.Id,
                document.Title,
                document.Description,
                document.DocumentType,
                document.Status,
                document.SigningOrder,
                document.ExpiresAt,
                signer.Rut,
                signer.Name,
                signer.Email,
                signer.Role,
                signer.Position,
                SignerStatus = signer.Status,
                signer.SignedAt,
                signer.RejectionReason,
                signer.TokenExpiresAt,
            })
            .SingleOrDefaultAsync(cancellationToken);

        return found is null
            ? null
            : new SignerDocumentView(
                found.Id,
                found.Title,
                found.Description,
                found.DocumentType,
                found.Status,
                found.SigningOrder,
                found.ExpiresAt,
                new SignerSelfView(
                    signerId,
                    found.Rut.ToString(),
                    found.Name,
                    found.Email.Value,
                    found.Role,
                    found.Position,
                    found.SignerStatus,
                    found.SignedAt,
                    found.RejectionReason,
                    found.TokenExpiresAt));
    }
}
