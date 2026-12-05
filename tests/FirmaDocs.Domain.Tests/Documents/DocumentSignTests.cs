using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Documents.Events;
using static FirmaDocs.Domain.Tests.Documents.DocumentFactory;

namespace FirmaDocs.Domain.Tests.Documents;

// docs/estados.md: "PENDING → SIGNING", column "Firmar / Rechazar" with note 3, and "Cuándo puede actuar".
public class DocumentSignTests
{
    private static readonly DateTimeOffset Later = Now.AddMinutes(5);

    [Fact]
    public void A_pending_signer_signs()
    {
        var document = Prepared();
        var signer = InOrder(document)[0];

        document.Sign(signer.Id, ActorOf(signer), Later);

        Assert.Equal(SignerStatus.Signing, signer.Status);
        Assert.Equal(Later, signer.SignedAt);
        Assert.Equal(DocumentStatus.InProgress, document.Status);
        var requested = Assert.IsType<SignatureRequested>(Assert.Single(document.Events));
        Assert.Equal(signer.Id, requested.SignerId);
        Assert.Equal(ActorOf(signer), requested.Actor);
    }

    [Fact]
    public void In_order_a_signer_waits_for_its_turn()
    {
        var document = Prepared(SigningOrder.Sequential);
        var second = InOrder(document)[1];

        var error = Assert.Throws<DomainException>(() => document.Sign(second.Id, ActorOf(second), Later));

        Assert.Equal(DocumentErrorCodes.InvalidSignerState, error.Code);
        Assert.Equal(SignerStatus.Waiting, second.Status);
    }

    [Fact]
    public void In_parallel_every_signer_can_sign()
    {
        var document = Prepared(SigningOrder.Parallel);

        foreach (var signer in document.Signers)
        {
            document.Sign(signer.Id, ActorOf(signer), Later);
        }

        Assert.All(document.Signers, signer => Assert.Equal(SignerStatus.Signing, signer.Status));
    }

    // "El firmante envía su firma dos veces": the second answers 409.
    [Fact]
    public void A_signer_signs_only_once()
    {
        var document = Prepared();
        var signer = InOrder(document)[0];
        document.Sign(signer.Id, ActorOf(signer), Later);

        var error = Assert.Throws<DomainException>(() => document.Sign(signer.Id, ActorOf(signer), Later));

        Assert.Equal(DocumentErrorCodes.InvalidSignerState, error.Code);
    }

    [Fact]
    public void Nobody_signs_before_the_document_is_prepared()
    {
        var document = Receive();
        var signer = InOrder(document)[0];

        var error = Assert.Throws<DomainException>(() => document.Sign(signer.Id, ActorOf(signer), Later));

        Assert.Equal(DocumentErrorCodes.InvalidState, error.Code);
    }

    // "Firmar después de la fecha de vencimiento, antes de que el sistema marque el documento como vencido".
    [Fact]
    public void Nobody_signs_after_the_expiration_date_even_before_the_document_expires()
    {
        var expiresAt = Now.AddHours(1);
        var document = Prepared(expiresAt: expiresAt);
        var signer = InOrder(document)[0];

        var error = Assert.Throws<DomainException>(() => document.Sign(signer.Id, ActorOf(signer), expiresAt));

        Assert.Equal(DocumentErrorCodes.DocumentExpired, error.Code);
        Assert.Equal(DocumentStatus.InProgress, document.Status);
        Assert.Equal(SignerStatus.Pending, signer.Status);
    }

    // docs/estados.md, note 6: the signer downloads the original under the same conditions as signing.
    [Fact]
    public void A_signer_can_act_only_while_pending_and_before_the_expiration_date()
    {
        var expiresAt = Now.AddHours(1);
        var document = Prepared(SigningOrder.Sequential, expiresAt);
        var (first, second) = (InOrder(document)[0], InOrder(document)[1]);

        document.EnsureSignerCanAct(first.Id, Later, "download");
        Assert.Equal(DocumentErrorCodes.InvalidSignerState, Assert.Throws<DomainException>(() => document.EnsureSignerCanAct(second.Id, Later, "download")).Code);
        Assert.Equal(DocumentErrorCodes.DocumentExpired, Assert.Throws<DomainException>(() => document.EnsureSignerCanAct(first.Id, expiresAt, "download")).Code);
        document.Sign(first.Id, ActorOf(first), Later);
        Assert.Equal(DocumentErrorCodes.InvalidSignerState, Assert.Throws<DomainException>(() => document.EnsureSignerCanAct(first.Id, Later, "download")).Code);
    }

    [Fact]
    public void A_signer_signs_only_its_own_signature()
    {
        var document = Prepared(SigningOrder.Parallel);
        var (first, second) = (InOrder(document)[0], InOrder(document)[1]);

        Assert.Throws<ArgumentException>(() => document.Sign(first.Id, ActorOf(second), Later));
        Assert.Throws<ArgumentException>(() => document.Sign(first.Id, Client, Later));
        Assert.Throws<ArgumentException>(() => document.Sign(first.Id, Actor.System, Later));
    }
}
