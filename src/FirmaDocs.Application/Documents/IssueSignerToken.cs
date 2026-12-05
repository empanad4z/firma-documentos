using FirmaDocs.Application.Actors;
using FirmaDocs.Application.Mailbox;
using FirmaDocs.Application.Persistence;
using FirmaDocs.Domain.Actors;

namespace FirmaDocs.Application.Documents;

/// <summary>
/// The client asks for a signer's token when it is going to hand it over, as in DocuSign's embedded signing
/// (ADR 0016). The new token replaces the previous one, lasts one day by default and, when the demo mailbox is
/// enabled, is written to it in the same transaction.
/// </summary>
public sealed class IssueSignerToken(
    IDocumentRepository documents,
    IDemoMailbox mailbox,
    IUnitOfWork unitOfWork,
    ICurrentActor currentActor,
    SignerTokenSettings settings,
    TimeProvider time)
{
    /// <returns>The token, or null when the document or the signer does not exist for this client (404, ADR 0008).</returns>
    /// <exception cref="Domain.DomainException">The document or the signer cannot get a token now (409).</exception>
    public async Task<IssuedSignerToken?> ExecuteAsync(Guid documentId, Guid signerId, CancellationToken cancellationToken)
    {
        if (currentActor.Actor is not { Type: ActorType.Client } client)
        {
            throw new InvalidOperationException("Only a client can issue signer tokens.");
        }

        var document = await documents.FindAsync(documentId, cancellationToken);
        if (document?.FindSigner(signerId) is not { } signer)
        {
            return null;
        }

        var now = time.GetUtcNow();
        var token = SignerToken.New();
        var expiresAt = now + settings.Lifetime;

        document.IssueSignerToken(signer.Id, token.Hash, expiresAt, client, now);
        mailbox.Add(MailboxMessage.SignerInvitation(document, signer, token.Value, expiresAt, now));
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new IssuedSignerToken(token.Value, expiresAt);
    }
}

public sealed record IssuedSignerToken(string Token, DateTimeOffset ExpiresAt);
