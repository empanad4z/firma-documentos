using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Documents.Events;
using static FirmaDocs.Domain.Tests.Documents.DocumentFactory;

namespace FirmaDocs.Domain.Tests.Documents;

// docs/estados.md: "FAILED → RECEIVED", "FAILED → IN_PROGRESS" and "FAILED → SIGNING", by support (note 4).
public class DocumentRetryTests
{
    private static readonly DateTimeOffset Later = Now.AddMinutes(30);

    [Fact]
    public void A_failed_preparation_is_received_again()
    {
        var document = PreparationFailed(FailureReason.ProcessingError);

        document.Retry(SupportPerson, Later);

        Assert.Equal(DocumentStatus.Received, document.Status);
        Assert.Null(document.FailureReason);
        Assert.All(document.Signers, signer => Assert.Equal(SignerStatus.Waiting, signer.Status));
        var retried = Assert.IsType<DocumentRetried>(Assert.Single(document.Events));
        Assert.Equal(DocumentStatus.Received, retried.To);
        Assert.Empty(retried.SignerIds);
        Assert.Equal(SupportPerson, retried.Actor);
    }

    [Fact]
    public void A_failed_signature_is_applied_again()
    {
        var document = SignatureFailed();
        var failed = InOrder(document)[0];
        var signedAt = failed.SignedAt;

        document.Retry(SupportPerson, Later);

        Assert.Equal(DocumentStatus.InProgress, document.Status);
        Assert.Null(document.FailureReason);
        Assert.Equal(SignerStatus.Signing, failed.Status);
        // When the signer signed is what counts for the expiration (docs/estados.md, "Vencimiento").
        Assert.Equal(signedAt, failed.SignedAt);
        Assert.True(document.IsApplyingSignature(failed.Id));
        var retried = Assert.IsType<DocumentRetried>(Assert.Single(document.Events));
        Assert.Equal(DocumentStatus.InProgress, retried.To);
        Assert.Equal([failed.Id], retried.SignerIds);
    }

    // "En paralelo, falla una firma mientras otra está en curso": once support retries, the document can be COMPLETED.
    [Fact]
    public void A_retried_signature_completes_the_document()
    {
        var document = SignatureFailed();
        var (failed, other) = (InOrder(document)[0], InOrder(document)[1]);
        // The signature in progress finishes while the document is FAILED; nobody new can sign until the retry.
        Apply(document, other, Later);
        Assert.Equal(DocumentStatus.Failed, document.Status);
        Assert.Throws<DomainException>(() => SignAt(document, 2, Later));

        document.Retry(SupportPerson, Later);
        Apply(document, failed, Later);
        Assert.Equal(DocumentStatus.InProgress, document.Status);
        Apply(document, SignAt(document, 2, Later), Later);

        Assert.Equal(DocumentStatus.Completed, document.Status);
        Assert.NotNull(document.SignedFile);
    }

    [Fact]
    public void An_unreadable_pdf_is_not_retried()
    {
        var document = PreparationFailed(FailureReason.PdfUnreadable);

        var error = Assert.Throws<DomainException>(() => document.Retry(SupportPerson, Later));

        Assert.Equal(DocumentErrorCodes.NotRetryable, error.Code);
        Assert.Equal(DocumentStatus.Failed, document.Status);
    }

    // "Pasa la fecha de vencimiento con el documento en FAILED": it can no longer be retried.
    [Fact]
    public void Nothing_is_retried_after_the_expiration_date()
    {
        var expiresAt = Now.AddHours(1);
        var document = SignatureFailed(expiresAt);

        var error = Assert.Throws<DomainException>(() => document.Retry(SupportPerson, expiresAt.AddSeconds(1)));

        Assert.Equal(DocumentErrorCodes.DocumentExpired, error.Code);
    }

    [Fact]
    public void Only_a_failed_document_is_retried()
    {
        var error = Assert.Throws<DomainException>(() => Prepared().Retry(SupportPerson, Later));

        Assert.Equal(DocumentErrorCodes.InvalidState, error.Code);
    }

    [Fact]
    public void Only_support_retries()
    {
        var document = SignatureFailed();

        Assert.Throws<ArgumentException>(() => document.Retry(Client, Later));
        Assert.Throws<ArgumentException>(() => document.Retry(Actor.System, Later));
    }
}
