using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Documents.Events;
using static FirmaDocs.Domain.Tests.Documents.DocumentFactory;

namespace FirmaDocs.Domain.Tests.Documents;

// docs/estados.md: "SIGNING → SIGNED", "SIGNING → FAILED", "IN_PROGRESS → COMPLETED" and "IN_PROGRESS → FAILED",
// executed by the system; ADR 0013 for the signed copy.
public class DocumentApplySignatureTests
{
    private static readonly DateTimeOffset Signed = Now.AddMinutes(5);
    private static readonly DateTimeOffset Applied = Signed.AddSeconds(7);

    [Fact]
    public void Applying_a_signature_keeps_the_receipt()
    {
        var document = Prepared(SigningOrder.Parallel);
        var signer = Signing(document, 0);
        var receipt = Receipt(Applied);

        document.ApplySignature(signer.Id, receipt, signedCopy: null, Actor.System, Applied);

        Assert.Equal(SignerStatus.Signed, signer.Status);
        Assert.Equal(receipt.Id, signer.SignatureReceipt);
        Assert.Equal(Applied, signer.SignatureAppliedAt);
        Assert.Equal(DocumentStatus.InProgress, document.Status);
        var applied = Assert.IsType<SignatureApplied>(Assert.Single(document.Events));
        Assert.Equal(signer.Id, applied.SignerId);
        Assert.Equal(Actor.System, applied.Actor);
    }

    // "En orden, pasa a PENDING el primero, y cada siguiente cuando la firma del anterior queda aplicada".
    [Fact]
    public void In_order_the_next_signer_can_act_once_the_previous_signature_is_applied()
    {
        var document = Prepared(SigningOrder.Sequential);
        var signer = Signing(document, 0);

        Assert.Equal(SignerStatus.Waiting, InOrder(document)[1].Status);
        document.ApplySignature(signer.Id, Receipt(Applied), null, Actor.System, Applied);

        Assert.Equal(
            [SignerStatus.Signed, SignerStatus.Pending, SignerStatus.Waiting],
            InOrder(document).Select(each => each.Status));
    }

    [Fact]
    public void The_last_signature_completes_the_document_with_its_signed_copy()
    {
        var document = Prepared(SigningOrder.Sequential);
        for (var position = 0; position < 2; position++)
        {
            var signer = Signing(document, position);
            Assert.False(document.IsCompletedBy(signer.Id));
            document.ApplySignature(signer.Id, Receipt(Applied), null, Actor.System, Applied);
        }

        var last = Signing(document, 2);
        Assert.True(document.IsCompletedBy(last.Id));
        var version = document.Version;
        document.ApplySignature(last.Id, Receipt(Applied), SignedCopy, Actor.System, Applied);

        Assert.Equal(DocumentStatus.Completed, document.Status);
        Assert.Equal(SignedCopy, document.SignedFile);
        Assert.All(document.Signers, signer => Assert.Equal(SignerStatus.Signed, signer.Status));

        // Both happen at the same moment; their versions keep the signature before the completion in the history.
        Assert.Equal(version + 2, document.Version);
        Assert.Collection(
            document.Events.TakeLast(2),
            change => Assert.Equal(version + 1, Assert.IsType<SignatureApplied>(change).Version),
            change => Assert.Equal(version + 2, Assert.IsType<DocumentCompleted>(change).Version));
    }

    // docs/estados.md, note 6: the signed copy is downloaded only once the document is COMPLETED.
    [Fact]
    public void The_signed_copy_exists_only_once_the_document_is_completed()
    {
        var document = Prepared(SigningOrder.Parallel, signers: [Signer("11.111.111-1")]);
        var signer = Signing(document, 0);

        Assert.Equal(DocumentErrorCodes.InvalidState, Assert.Throws<DomainException>(document.RequireSignedCopy).Code);
        document.ApplySignature(signer.Id, Receipt(Applied), SignedCopy, Actor.System, Applied);

        Assert.Equal(SignedCopy, document.RequireSignedCopy());
    }

    // ADR 0013: every COMPLETED document has its signed copy, and only the last signature generates one.
    [Fact]
    public void Only_the_last_signature_comes_with_a_signed_copy()
    {
        var document = Prepared(SigningOrder.Parallel, signers: [Signer("11.111.111-1")]);
        var signer = Signing(document, 0);

        Assert.Throws<ArgumentException>(() => document.ApplySignature(signer.Id, Receipt(Applied), null, Actor.System, Applied));

        var other = Prepared(SigningOrder.Parallel);
        var first = Signing(other, 0);
        Assert.Throws<ArgumentException>(() => other.ApplySignature(first.Id, Receipt(Applied), SignedCopy, Actor.System, Applied));
        Assert.Equal(SignerStatus.Signing, first.Status);
    }

    // "Dos firmantes en paralelo firman a la vez": both signatures are applied.
    [Fact]
    public void Two_parallel_signatures_are_both_applied()
    {
        var document = Prepared(SigningOrder.Parallel, signers: [Signer("11.111.111-1"), Signer("12.345.678-5")]);
        var (first, second) = (Signing(document, 0), Signing(document, 1));

        document.ApplySignature(first.Id, Receipt(Applied), null, Actor.System, Applied);
        document.ApplySignature(second.Id, Receipt(Applied), SignedCopy, Actor.System, Applied);

        Assert.Equal(DocumentStatus.Completed, document.Status);
    }

    // "Vencer con una firma en curso": the signature is applied.
    [Fact]
    public void A_signature_in_progress_is_applied_after_the_expiration_date()
    {
        var expiresAt = Signed.AddMinutes(1);
        var document = Prepared(SigningOrder.Parallel, expiresAt, [Signer("11.111.111-1")]);
        var signer = Signing(document, 0);

        document.ApplySignature(signer.Id, Receipt(expiresAt.AddMinutes(5)), SignedCopy, Actor.System, expiresAt.AddMinutes(5));

        Assert.Equal(DocumentStatus.Completed, document.Status);
    }

    [Fact]
    public void A_signature_that_is_not_in_progress_is_not_applied()
    {
        var document = Prepared(SigningOrder.Parallel);
        var pending = InOrder(document)[0];

        Assert.False(document.IsApplyingSignature(pending.Id));
        var error = Assert.Throws<DomainException>(
            () => document.ApplySignature(pending.Id, Receipt(Applied), null, Actor.System, Applied));

        Assert.Equal(DocumentErrorCodes.InvalidSignerState, error.Code);
    }

    [Fact]
    public void Only_the_system_applies_signatures()
    {
        var document = Prepared();
        var signer = Signing(document, 0);

        Assert.Throws<ArgumentException>(() => document.ApplySignature(signer.Id, Receipt(Applied), null, ActorOf(signer), Applied));
    }

    // "El proveedor falla en todos los reintentos": the signer and the document are FAILED.
    [Fact]
    public void A_failed_signature_fails_the_document()
    {
        var document = Prepared();
        var signer = Signing(document, 0);

        document.FailSignature(signer.Id, FailureReason.SigningProviderUnavailable, Actor.System, Applied);

        Assert.Equal(SignerStatus.Failed, signer.Status);
        Assert.Equal(DocumentStatus.Failed, document.Status);
        Assert.Equal(FailureReason.SigningProviderUnavailable, document.FailureReason);
        var failed = Assert.IsType<SignatureFailed>(Assert.Single(document.Events));
        Assert.Equal(signer.Id, failed.SignerId);
        Assert.Equal(DocumentStatus.InProgress, failed.From);
        Assert.Equal(FailureReason.SigningProviderUnavailable, failed.Reason);
    }

    // "En paralelo, falla una firma mientras otra está en curso": the document is FAILED and the other one finishes.
    [Fact]
    public void In_parallel_the_other_signature_finishes_after_one_fails()
    {
        var document = Prepared(SigningOrder.Parallel, signers: [Signer("11.111.111-1"), Signer("12.345.678-5")]);
        var (failing, other) = (Signing(document, 0), Signing(document, 1));

        document.FailSignature(failing.Id, FailureReason.SigningProviderUnavailable, Actor.System, Applied);
        Assert.True(document.IsApplyingSignature(other.Id));
        Assert.False(document.IsCompletedBy(other.Id));
        document.ApplySignature(other.Id, Receipt(Applied), null, Actor.System, Applied);

        Assert.Equal(SignerStatus.Signed, other.Status);
        Assert.Equal(SignerStatus.Failed, failing.Status);
        Assert.Equal(DocumentStatus.Failed, document.Status);
    }

    [Fact]
    public void Only_a_signature_in_progress_can_fail()
    {
        var document = Prepared();
        var pending = InOrder(document)[0];

        var error = Assert.Throws<DomainException>(
            () => document.FailSignature(pending.Id, FailureReason.ProcessingError, Actor.System, Applied));

        Assert.Equal(DocumentErrorCodes.InvalidSignerState, error.Code);
        Assert.Equal(DocumentStatus.InProgress, document.Status);
    }

    private static Signer Signing(Document document, int position)
    {
        var signer = InOrder(document)[position];
        document.Sign(signer.Id, ActorOf(signer), Signed);
        document.ClearEvents();
        return signer;
    }
}
