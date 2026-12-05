using System.Security.Cryptography;
using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Documents.Events;
using static FirmaDocs.Domain.Tests.Documents.DocumentFactory;

namespace FirmaDocs.Domain.Tests.Documents;

// docs/estados.md, column "Emitir token" and note 5; ADR 0016.
public class DocumentIssueSignerTokenTests
{
    private static readonly DateTimeOffset Later = Now.AddMinutes(5);
    private static readonly DateTimeOffset TokenExpiresAt = Later.AddDays(1);

    [Fact]
    public void A_waiting_signer_of_a_received_document_gets_a_token()
    {
        var document = Receive();
        document.ClearEvents();
        var signer = FirstSigner(document);
        var hash = NewHash();

        document.IssueSignerToken(signer.Id, hash, TokenExpiresAt, Client, Later);

        Assert.Equal(SignerStatus.Waiting, signer.Status);
        Assert.Equal(hash, signer.TokenHash);
        Assert.Equal(TokenExpiresAt, signer.TokenExpiresAt);
        Assert.Equal(DocumentStatus.Received, document.Status);
        Assert.Equal(2, document.Version);
        var issued = Assert.IsType<SignerTokenIssued>(Assert.Single(document.Events));
        Assert.Equal(signer.Id, issued.SignerId);
        Assert.Equal(Client, issued.Actor);
        Assert.Equal(TokenExpiresAt, issued.TokenExpiresAt);
    }

    [Fact]
    public void A_pending_signer_of_a_document_in_progress_gets_a_token()
    {
        var document = Receive();
        document.Prepare(Actor.System, Later);
        var signer = FirstSigner(document);

        document.IssueSignerToken(signer.Id, NewHash(), TokenExpiresAt, Client, Later);

        Assert.Equal(SignerStatus.Pending, signer.Status);
        Assert.NotNull(signer.TokenHash);
    }

    [Fact]
    public void A_new_token_replaces_the_previous_one()
    {
        var document = Receive();
        var signer = FirstSigner(document);
        var second = NewHash();

        document.IssueSignerToken(signer.Id, NewHash(), TokenExpiresAt, Client, Later);
        document.IssueSignerToken(signer.Id, second, TokenExpiresAt.AddHours(1), Client, Later.AddHours(1));

        Assert.Equal(second, signer.TokenHash);
        Assert.Equal(TokenExpiresAt.AddHours(1), signer.TokenExpiresAt);
        Assert.Equal(3, document.Version);
    }

    [Fact]
    public void A_failed_document_does_not_issue_tokens()
    {
        var document = Receive();
        document.FailPreparation(FailureReason.PdfUnreadable, Actor.System, Later);

        var error = Assert.Throws<DomainException>(
            () => document.IssueSignerToken(FirstSigner(document).Id, NewHash(), TokenExpiresAt, Client, Later));

        Assert.Equal(DocumentErrorCodes.InvalidState, error.Code);
        Assert.Null(FirstSigner(document).TokenHash);
    }

    [Fact]
    public void No_token_is_issued_after_the_expiration_date()
    {
        var document = Receive(expiresAt: Now.AddMinutes(1));

        var error = Assert.Throws<DomainException>(
            () => document.IssueSignerToken(FirstSigner(document).Id, NewHash(), TokenExpiresAt, Client, Now.AddMinutes(1)));

        Assert.Equal(DocumentErrorCodes.DocumentExpired, error.Code);
        Assert.Equal(1, document.Version);
    }

    [Fact]
    public void Only_the_documents_client_issues_tokens()
    {
        var document = Receive();
        var otherClient = new Actor(ActorType.Client, Guid.NewGuid());

        Assert.Throws<ArgumentException>(
            () => document.IssueSignerToken(FirstSigner(document).Id, NewHash(), TokenExpiresAt, otherClient, Later));
        Assert.Throws<ArgumentException>(
            () => document.IssueSignerToken(FirstSigner(document).Id, NewHash(), TokenExpiresAt, Actor.System, Later));
    }

    [Fact]
    public void The_signer_must_belong_to_the_document() =>
        Assert.Throws<ArgumentException>(
            () => Receive().IssueSignerToken(Guid.NewGuid(), NewHash(), TokenExpiresAt, Client, Later));

    private static Signer FirstSigner(Document document) => document.Signers.Single(signer => signer.Position == 1);

    private static byte[] NewHash() => SHA256.HashData(RandomNumberGenerator.GetBytes(32));
}
