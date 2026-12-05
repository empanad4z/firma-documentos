using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Documents.Events;
using static FirmaDocs.Domain.Tests.Documents.DocumentFactory;

namespace FirmaDocs.Domain.Tests.Documents;

// docs/estados.md: "RECEIVED → CANCELLED", "IN_PROGRESS → CANCELLED", "FAILED → CANCELLED" and "SIGNING → INTERRUPTED".
public class DocumentCancelTests
{
    private static readonly DateTimeOffset Later = Now.AddMinutes(5);

    [Fact]
    public void A_received_document_is_cancelled()
    {
        var document = Receive();

        document.Cancel(Client, Later);

        Assert.Equal(DocumentStatus.Cancelled, document.Status);
        Assert.All(document.Signers, signer => Assert.Equal(SignerStatus.Waiting, signer.Status));
        var cancelled = Assert.IsType<DocumentCancelled>(document.Events[^1]);
        Assert.Equal(DocumentStatus.Received, cancelled.From);
        Assert.Equal(Client, cancelled.Actor);
    }

    [Fact]
    public void A_document_in_progress_is_cancelled_while_someone_can_still_sign()
    {
        var document = Prepared(SigningOrder.Sequential);

        document.Cancel(Client, Later);

        Assert.Equal(DocumentStatus.Cancelled, document.Status);
        // Those who did not act keep their state; the document's state explains why (docs/estados.md, "Estados").
        Assert.Equal(
            [SignerStatus.Pending, SignerStatus.Waiting, SignerStatus.Waiting],
            InOrder(document).Select(signer => signer.Status));
        Assert.Equal(DocumentStatus.InProgress, Assert.IsType<DocumentCancelled>(Assert.Single(document.Events)).From);
    }

    // "Cancelar con una firma en curso": the signature in progress is INTERRUPTED and never applied.
    [Fact]
    public void Cancelling_interrupts_the_signatures_in_progress()
    {
        var document = Prepared(SigningOrder.Parallel);
        var signing = SignAt(document, 0, Later);

        document.Cancel(Client, Later);

        Assert.Equal(SignerStatus.Interrupted, signing.Status);
        Assert.False(document.IsApplyingSignature(signing.Id));
    }

    // "Cancelar cuando la firma en curso es la última": everyone signed, so the document will be COMPLETED.
    [Fact]
    public void The_last_signature_in_progress_cannot_be_cancelled()
    {
        var document = Prepared(SigningOrder.Parallel, signers: [DocumentFactory.Signer("11.111.111-1")]);
        var signing = SignAt(document, 0, Later);

        var error = Assert.Throws<DomainException>(() => document.Cancel(Client, Later));

        Assert.Equal(DocumentErrorCodes.InvalidState, error.Code);
        Assert.Equal(SignerStatus.Signing, signing.Status);
        Assert.Equal(DocumentStatus.InProgress, document.Status);
    }

    // "Cancelar un documento en FAILED": signatures in progress are INTERRUPTED; FAILED signers stay FAILED.
    [Fact]
    public void A_failed_document_is_cancelled()
    {
        var document = SignatureFailed();
        var (failed, signing) = (InOrder(document)[0], InOrder(document)[1]);

        document.Cancel(Client, Later);

        Assert.Equal(DocumentStatus.Cancelled, document.Status);
        Assert.Null(document.FailureReason);
        Assert.Equal(SignerStatus.Failed, failed.Status);
        Assert.Equal(SignerStatus.Interrupted, signing.Status);
        Assert.Equal(DocumentStatus.Failed, Assert.IsType<DocumentCancelled>(Assert.Single(document.Events)).From);
    }

    [Theory]
    [InlineData(DocumentStatus.Completed)]
    [InlineData(DocumentStatus.Rejected)]
    [InlineData(DocumentStatus.Cancelled)]
    [InlineData(DocumentStatus.Expired)]
    public void A_finished_document_cannot_be_cancelled(DocumentStatus status)
    {
        var document = InFinalState(status);

        var error = Assert.Throws<DomainException>(() => document.Cancel(Client, Later));

        Assert.Equal(DocumentErrorCodes.InvalidState, error.Code);
        Assert.Equal(status, document.Status);
        Assert.Empty(document.Events);
    }

    // Cancelling starts nothing new, so it does not compare with the expiration date (docs/estados.md, "Vencimiento").
    [Fact]
    public void A_document_past_its_date_is_cancelled_before_the_periodic_check()
    {
        var expiresAt = Now.AddHours(1);
        var document = Prepared(expiresAt: expiresAt);

        document.Cancel(Client, expiresAt.AddMinutes(1));

        Assert.Equal(DocumentStatus.Cancelled, document.Status);
    }

    [Fact]
    public void Only_the_documents_client_cancels()
    {
        var document = Prepared();

        Assert.Throws<ArgumentException>(() => document.Cancel(OtherClient, Later));
        Assert.Throws<ArgumentException>(() => document.Cancel(SupportPerson, Later));
        Assert.Equal(DocumentStatus.InProgress, document.Status);
    }

    [Fact]
    public void Cancelling_changes_the_version()
    {
        var document = Prepared();
        var version = document.Version;

        document.Cancel(Client, Later);

        Assert.Equal(version + 1, document.Version);
        Assert.Equal(Later, document.UpdatedAt);
    }
}
