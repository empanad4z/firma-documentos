using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Documents.Events;
using static FirmaDocs.Domain.Tests.Documents.DocumentFactory;

namespace FirmaDocs.Domain.Tests.Documents;

// docs/estados.md: "WAITING, PENDING → REPLACED", with the same rules as issuing a token (note 2).
public class DocumentReplaceSignerTests
{
    private static readonly DateTimeOffset Later = Now.AddMinutes(5);

    private static readonly NewSigner Replacement =
        new(Rut.Parse("15.555.555-6"), "Jefa de RR. HH.", Email.Parse("jefa@example.com"));

    [Fact]
    public void A_waiting_signer_is_replaced_in_the_same_position()
    {
        var document = Receive();
        var replaced = InOrder(document)[1];
        document.ClearEvents();

        var replacement = document.ReplaceSigner(replaced.Id, Replacement, Client, Later);

        Assert.Equal(SignerStatus.Replaced, replaced.Status);
        Assert.Equal(replacement.Id, replaced.ReplacedById);
        Assert.Equal(SignerStatus.Waiting, replacement.Status);
        Assert.Equal(replaced.Position, replacement.Position);
        Assert.Equal(Replacement.Rut, replacement.Rut);
        Assert.Equal(document.Id, replacement.DocumentId);
        Assert.Equal(document.ClientId, replacement.ClientId);
        Assert.Null(replacement.TokenHash);
        Assert.Equal(4, document.Signers.Count);
        var replacedEvent = Assert.IsType<SignerReplaced>(Assert.Single(document.Events));
        Assert.Equal((replaced.Id, replacement.Id), (replacedEvent.SignerId, replacedEvent.ReplacementId));
    }

    // "El nuevo firmante toma su posición y su estado": in order, a PENDING signer's replacement can act right away.
    [Fact]
    public void A_pending_signers_replacement_can_act()
    {
        var document = Prepared(SigningOrder.Sequential);

        var replacement = document.ReplaceSigner(InOrder(document)[0].Id, Replacement, Client, Later);
        document.Sign(replacement.Id, ActorOf(replacement), Later);

        Assert.Equal(SignerStatus.Signing, replacement.Status);
    }

    [Fact]
    public void The_flow_completes_with_the_replacement()
    {
        var document = Prepared(SigningOrder.Sequential, signers: [DocumentFactory.Signer("11.111.111-1"), DocumentFactory.Signer("12.345.678-5")]);
        var replacement = document.ReplaceSigner(InOrder(document)[1].Id, Replacement, Client, Later);
        Apply(document, SignAt(document, 0, Later), Later);

        Assert.Equal(SignerStatus.Pending, replacement.Status);
        document.Sign(replacement.Id, ActorOf(replacement), Later);

        Assert.True(document.IsCompletedBy(replacement.Id));
        Apply(document, replacement, Later);
        Assert.Equal(DocumentStatus.Completed, document.Status);
    }

    [Fact]
    public void The_replaced_signer_can_no_longer_act()
    {
        var document = Prepared(SigningOrder.Parallel);
        var replaced = InOrder(document)[0];
        document.ReplaceSigner(replaced.Id, Replacement, Client, Later);

        var sign = Assert.Throws<DomainException>(() => document.Sign(replaced.Id, ActorOf(replaced), Later));
        var token = Assert.Throws<DomainException>(
            () => document.IssueSignerToken(replaced.Id, new byte[FirmaDocs.Domain.Documents.Signer.TokenHashLength], Later.AddDays(1), Client, Later));

        Assert.Equal(DocumentErrorCodes.InvalidSignerState, sign.Code);
        Assert.Equal(DocumentErrorCodes.InvalidSignerState, token.Code);
    }

    // "Reemplazar a un firmante con su firma en curso": only from WAITING or PENDING.
    [Fact]
    public void A_signer_who_signed_is_not_replaced()
    {
        var document = Prepared(SigningOrder.Parallel);
        var signing = SignAt(document, 0, Later);
        var signed = SignAt(document, 1, Later);
        Apply(document, signed, Later);

        foreach (var signer in new[] { signing, signed })
        {
            var error = Assert.Throws<DomainException>(() => document.ReplaceSigner(signer.Id, Replacement, Client, Later));
            Assert.Equal(DocumentErrorCodes.InvalidSignerState, error.Code);
        }
    }

    [Fact]
    public void A_replaced_signer_is_not_replaced_again()
    {
        var document = Receive();
        var replaced = InOrder(document)[0];
        document.ReplaceSigner(replaced.Id, Replacement, Client, Later);

        var error = Assert.Throws<DomainException>(
            () => document.ReplaceSigner(replaced.Id, DocumentFactory.Signer("16.666.666-K"), Client, Later));

        Assert.Equal(DocumentErrorCodes.InvalidSignerState, error.Code);
    }

    [Fact]
    public void A_failed_document_does_not_replace_signers()
    {
        var document = PreparationFailed(FailureReason.ProcessingError);

        var error = Assert.Throws<DomainException>(
            () => document.ReplaceSigner(InOrder(document)[0].Id, Replacement, Client, Later));

        Assert.Equal(DocumentErrorCodes.InvalidState, error.Code);
    }

    [Theory]
    [InlineData(DocumentStatus.Rejected)]
    [InlineData(DocumentStatus.Cancelled)]
    [InlineData(DocumentStatus.Expired)]
    public void A_finished_document_does_not_replace_signers(DocumentStatus status)
    {
        var document = InFinalState(status);
        var waiting = InOrder(document).Last();

        var error = Assert.Throws<DomainException>(() => document.ReplaceSigner(waiting.Id, Replacement, Client, Later));

        Assert.Equal(DocumentErrorCodes.InvalidState, error.Code);
    }

    [Fact]
    public void No_signer_is_replaced_after_the_expiration_date()
    {
        var expiresAt = Now.AddHours(1);
        var document = Prepared(expiresAt: expiresAt);

        var error = Assert.Throws<DomainException>(
            () => document.ReplaceSigner(InOrder(document)[1].Id, Replacement, Client, expiresAt.AddSeconds(1)));

        Assert.Equal(DocumentErrorCodes.DocumentExpired, error.Code);
    }

    [Fact]
    public void The_replacement_cannot_have_another_active_signers_rut()
    {
        var document = Receive();
        var other = InOrder(document)[2];

        var error = Assert.Throws<DomainException>(
            () => document.ReplaceSigner(InOrder(document)[0].Id, Replacement with { Rut = other.Rut }, Client, Later));

        Assert.Equal(DocumentErrorCodes.DuplicateSigner, error.Code);
    }

    // To fix a wrong name or email, the replacement keeps the replaced signer's RUT.
    [Fact]
    public void The_replacement_may_keep_the_replaced_signers_rut()
    {
        var document = Receive();
        var replaced = InOrder(document)[0];

        var replacement = document.ReplaceSigner(replaced.Id, Replacement with { Rut = replaced.Rut }, Client, Later);

        Assert.Equal(replaced.Rut, replacement.Rut);
    }

    [Fact]
    public void A_replaced_signers_rut_is_free_again()
    {
        var document = Receive();
        var (first, second) = (InOrder(document)[0], InOrder(document)[1]);
        document.ReplaceSigner(first.Id, Replacement, Client, Later);

        var replacement = document.ReplaceSigner(second.Id, Replacement with { Rut = first.Rut }, Client, Later);

        Assert.Equal(first.Rut, replacement.Rut);
    }

    [Fact]
    public void Only_the_documents_client_replaces_signers()
    {
        var document = Receive();

        Assert.Throws<ArgumentException>(
            () => document.ReplaceSigner(InOrder(document)[0].Id, Replacement, OtherClient, Later));
        Assert.Throws<ArgumentException>(
            () => document.ReplaceSigner(InOrder(document)[0].Id, Replacement, new Actor(ActorType.Support, Guid.NewGuid()), Later));
    }

    [Fact]
    public void The_signer_must_belong_to_the_document() =>
        Assert.Throws<ArgumentException>(() => Receive().ReplaceSigner(Guid.NewGuid(), Replacement, Client, Later));
}
