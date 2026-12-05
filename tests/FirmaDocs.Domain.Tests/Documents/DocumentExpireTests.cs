using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Documents.Events;
using static FirmaDocs.Domain.Tests.Documents.DocumentFactory;

namespace FirmaDocs.Domain.Tests.Documents;

// docs/estados.md: "RECEIVED → EXPIRED", "IN_PROGRESS → EXPIRED" and "Vencimiento".
public class DocumentExpireTests
{
    private static readonly DateTimeOffset ExpiresAt = Now.AddHours(1);
    private static readonly DateTimeOffset AfterDate = ExpiresAt.AddMinutes(1);

    [Fact]
    public void A_received_document_expires_after_its_date()
    {
        var document = Receive(expiresAt: ExpiresAt);
        document.ClearEvents();

        Assert.True(document.CanExpire(AfterDate));
        document.Expire(Actor.System, AfterDate);

        Assert.Equal(DocumentStatus.Expired, document.Status);
        var expired = Assert.IsType<DocumentExpired>(Assert.Single(document.Events));
        Assert.Equal(DocumentStatus.Received, expired.From);
        Assert.Equal(Actor.System, expired.Actor);
    }

    [Fact]
    public void A_document_in_progress_expires_and_its_pending_signers_keep_their_state()
    {
        var document = Prepared(SigningOrder.Sequential, ExpiresAt);
        Apply(document, SignAt(document, 0, Now.AddMinutes(5)), Now.AddMinutes(6));

        document.Expire(Actor.System, AfterDate);

        Assert.Equal(DocumentStatus.Expired, document.Status);
        Assert.Equal(
            [SignerStatus.Signed, SignerStatus.Pending, SignerStatus.Waiting],
            InOrder(document).Select(signer => signer.Status));
    }

    [Fact]
    public void A_document_does_not_expire_before_its_date()
    {
        var document = Prepared(expiresAt: ExpiresAt);

        Assert.False(document.CanExpire(ExpiresAt.AddSeconds(-1)));
        Assert.Throws<InvalidOperationException>(() => document.Expire(Actor.System, ExpiresAt.AddSeconds(-1)));
        Assert.Equal(DocumentStatus.InProgress, document.Status);
    }

    [Fact]
    public void A_document_without_a_date_never_expires() =>
        Assert.False(Prepared().CanExpire(DateTimeOffset.MaxValue));

    // "Vencer con una firma en curso": the signature is applied and the document expires once it ends.
    [Fact]
    public void A_signature_in_progress_finishes_before_the_document_expires()
    {
        var document = Prepared(SigningOrder.Parallel, ExpiresAt);
        var signing = SignAt(document, 0, ExpiresAt.AddSeconds(-1));

        Assert.False(document.CanExpire(AfterDate));
        Apply(document, signing, AfterDate);

        Assert.Equal(SignerStatus.Signed, signing.Status);
        Assert.True(document.CanExpire(AfterDate));
    }

    // "Vencer con una firma en curso": if it was the last signature, the document is COMPLETED.
    [Fact]
    public void The_last_signature_in_progress_completes_the_document_after_its_date()
    {
        var document = Prepared(SigningOrder.Parallel, ExpiresAt, [DocumentFactory.Signer("11.111.111-1")]);
        var signing = SignAt(document, 0, ExpiresAt.AddSeconds(-1));

        Apply(document, signing, AfterDate);

        Assert.Equal(DocumentStatus.Completed, document.Status);
        Assert.False(document.CanExpire(AfterDate));
    }

    // "Pasa la fecha de vencimiento con el documento en FAILED": it stays FAILED.
    [Fact]
    public void A_failed_document_does_not_expire()
    {
        var document = PreparationFailed(FailureReason.ProcessingError, ExpiresAt);

        Assert.False(document.CanExpire(AfterDate));
    }

    [Theory]
    [InlineData(DocumentStatus.Completed)]
    [InlineData(DocumentStatus.Rejected)]
    [InlineData(DocumentStatus.Cancelled)]
    [InlineData(DocumentStatus.Expired)]
    public void A_finished_document_does_not_expire(DocumentStatus status) =>
        Assert.False(InFinalState(status).CanExpire(DateTimeOffset.MaxValue));

    [Fact]
    public void Only_the_system_expires_documents()
    {
        var document = Prepared(expiresAt: ExpiresAt);

        Assert.Throws<ArgumentException>(() => document.Expire(Client, AfterDate));
    }
}
