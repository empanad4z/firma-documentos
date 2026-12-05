using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Documents.Events;
using static FirmaDocs.Domain.Tests.Documents.DocumentFactory;

namespace FirmaDocs.Domain.Tests.Documents;

// docs/estados.md: "RECEIVED → IN_PROGRESS" and "RECEIVED → FAILED", both executed by the system.
public class DocumentPrepareTests
{
    private static readonly DateTimeOffset Later = Now.AddSeconds(2);

    [Fact]
    public void Preparing_opens_the_flow()
    {
        var document = Receive();
        document.ClearEvents();

        document.Prepare(Actor.System, Later);

        Assert.Equal(DocumentStatus.InProgress, document.Status);
        Assert.Equal(2, document.Version);
        Assert.Equal(Later, document.UpdatedAt);
        var prepared = Assert.IsType<DocumentPrepared>(Assert.Single(document.Events));
        Assert.Equal(Actor.System, prepared.Actor);
        Assert.Equal(Later, prepared.OccurredAt);
    }

    [Fact]
    public void In_parallel_every_signer_can_act()
    {
        var document = Receive(SigningOrder.Parallel);

        document.Prepare(Actor.System, Later);

        Assert.All(document.Signers, signer => Assert.Equal(SignerStatus.Pending, signer.Status));
    }

    [Fact]
    public void In_order_only_the_first_signer_can_act()
    {
        var document = Receive(SigningOrder.Sequential);

        document.Prepare(Actor.System, Later);

        Assert.Equal(
            [SignerStatus.Pending, SignerStatus.Waiting, SignerStatus.Waiting],
            document.Signers.OrderBy(signer => signer.Position).Select(signer => signer.Status));
    }

    [Fact]
    public void A_document_is_prepared_only_once()
    {
        var document = Receive();
        document.Prepare(Actor.System, Later);

        var error = Assert.Throws<DomainException>(() => document.Prepare(Actor.System, Later));

        Assert.Equal(DocumentErrorCodes.InvalidState, error.Code);
        Assert.Equal(2, document.Version);
    }

    [Fact]
    public void Only_the_system_prepares_a_document() =>
        Assert.Throws<ArgumentException>(() => Receive().Prepare(Client, Later));

    [Theory]
    [InlineData(FailureReason.PdfUnreadable)]
    [InlineData(FailureReason.ProcessingError)]
    public void A_failed_preparation_keeps_its_reason(FailureReason reason)
    {
        var document = Receive();
        document.ClearEvents();

        document.FailPreparation(reason, Actor.System, Later);

        Assert.Equal(DocumentStatus.Failed, document.Status);
        Assert.Equal(reason, document.FailureReason);
        Assert.All(document.Signers, signer => Assert.Equal(SignerStatus.Waiting, signer.Status));
        var failed = Assert.IsType<DocumentFailed>(Assert.Single(document.Events));
        Assert.Equal(DocumentStatus.Received, failed.From);
        Assert.Equal(reason, failed.Reason);
    }

    [Fact]
    public void A_prepared_document_cannot_fail_its_preparation()
    {
        var document = Receive();
        document.Prepare(Actor.System, Later);

        var error = Assert.Throws<DomainException>(
            () => document.FailPreparation(FailureReason.PdfUnreadable, Actor.System, Later));

        Assert.Equal(DocumentErrorCodes.InvalidState, error.Code);
        Assert.Equal(DocumentStatus.InProgress, document.Status);
    }
}
