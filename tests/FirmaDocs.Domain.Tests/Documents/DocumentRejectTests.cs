using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Documents.Events;
using static FirmaDocs.Domain.Tests.Documents.DocumentFactory;

namespace FirmaDocs.Domain.Tests.Documents;

// docs/estados.md: "PENDING → REJECTED", "IN_PROGRESS → REJECTED" and "SIGNING → INTERRUPTED".
public class DocumentRejectTests
{
    private const string Reason = "El sueldo no coincide con lo acordado.";
    private static readonly DateTimeOffset Later = Now.AddMinutes(5);

    [Fact]
    public void A_pending_signer_rejects_and_stops_the_flow()
    {
        var document = Prepared(SigningOrder.Sequential);
        var signer = InOrder(document)[0];

        document.Reject(signer.Id, Reason, ActorOf(signer), Later);

        Assert.Equal(DocumentStatus.Rejected, document.Status);
        Assert.Equal(SignerStatus.Rejected, signer.Status);
        Assert.Equal(Reason, signer.RejectionReason);
        // Those who did not act keep their state; the document's state explains why (docs/estados.md, "Estados").
        Assert.Equal([SignerStatus.Waiting, SignerStatus.Waiting], InOrder(document).Skip(1).Select(each => each.Status));
        var rejected = Assert.IsType<DocumentRejected>(Assert.Single(document.Events));
        Assert.Equal(signer.Id, rejected.SignerId);
        Assert.Equal(ActorOf(signer), rejected.Actor);
    }

    // "Rechazar en paralelo mientras otra firma está en curso": REJECTED, and the signature in progress is INTERRUPTED.
    [Fact]
    public void Rejecting_interrupts_the_signatures_in_progress()
    {
        var document = Prepared(SigningOrder.Parallel);
        var (signing, rejecting) = (InOrder(document)[0], InOrder(document)[1]);
        document.Sign(signing.Id, ActorOf(signing), Later);

        document.Reject(rejecting.Id, Reason, ActorOf(rejecting), Later);

        Assert.Equal(SignerStatus.Interrupted, signing.Status);
        Assert.False(document.IsApplyingSignature(signing.Id));
        Assert.Equal(SignerStatus.Pending, InOrder(document)[2].Status);
    }

    [Fact]
    public void A_signer_who_signed_cannot_reject()
    {
        var document = Prepared();
        var signer = InOrder(document)[0];
        document.Sign(signer.Id, ActorOf(signer), Later);

        var error = Assert.Throws<DomainException>(() => document.Reject(signer.Id, Reason, ActorOf(signer), Later));

        Assert.Equal(DocumentErrorCodes.InvalidSignerState, error.Code);
        Assert.Equal(DocumentStatus.InProgress, document.Status);
    }

    [Fact]
    public void A_rejected_document_accepts_no_more_rejections()
    {
        var document = Prepared(SigningOrder.Parallel);
        var (first, second) = (InOrder(document)[0], InOrder(document)[1]);
        document.Reject(first.Id, Reason, ActorOf(first), Later);

        var error = Assert.Throws<DomainException>(() => document.Reject(second.Id, Reason, ActorOf(second), Later));

        Assert.Equal(DocumentErrorCodes.InvalidState, error.Code);
    }

    [Fact]
    public void Nobody_rejects_after_the_expiration_date()
    {
        var expiresAt = Now.AddHours(1);
        var document = Prepared(expiresAt: expiresAt);
        var signer = InOrder(document)[0];

        var error = Assert.Throws<DomainException>(() => document.Reject(signer.Id, Reason, ActorOf(signer), expiresAt.AddSeconds(1)));

        Assert.Equal(DocumentErrorCodes.DocumentExpired, error.Code);
    }

    [Fact]
    public void A_rejection_needs_a_reason()
    {
        var document = Prepared();
        var signer = InOrder(document)[0];

        Assert.ThrowsAny<ArgumentException>(() => document.Reject(signer.Id, " ", ActorOf(signer), Later));
        Assert.ThrowsAny<ArgumentException>(
            () => document.Reject(signer.Id, new string('x', Domain.Documents.Signer.RejectionReasonMaxLength + 1), ActorOf(signer), Later));
        Assert.Equal(DocumentStatus.InProgress, document.Status);
    }
}
