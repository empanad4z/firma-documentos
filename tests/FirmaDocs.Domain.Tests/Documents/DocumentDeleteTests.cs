using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Documents.Events;
using static FirmaDocs.Domain.Tests.Documents.DocumentFactory;

namespace FirmaDocs.Domain.Tests.Documents;

// docs/estados.md: deleting is a soft delete, apart from the state, and only of a finished document.
public class DocumentDeleteTests
{
    private static readonly DateTimeOffset Later = Now.AddDays(1);

    [Theory]
    [InlineData(DocumentStatus.Completed)]
    [InlineData(DocumentStatus.Rejected)]
    [InlineData(DocumentStatus.Cancelled)]
    [InlineData(DocumentStatus.Expired)]
    public void A_finished_document_is_deleted_keeping_its_state(DocumentStatus status)
    {
        var document = InFinalState(status);

        document.Delete(Client, Later);

        Assert.Equal(Later, document.DeletedAt);
        Assert.Equal(status, document.Status);
        var deleted = Assert.IsType<DocumentDeleted>(Assert.Single(document.Events));
        Assert.Equal(Client, deleted.Actor);
    }

    // "Eliminar un documento en curso": the client cancels it first.
    [Fact]
    public void A_document_in_progress_is_not_deleted()
    {
        var received = Receive();
        var inProgress = Prepared();
        var failed = PreparationFailed(FailureReason.ProcessingError);

        foreach (var document in new[] { received, inProgress, failed })
        {
            var error = Assert.Throws<DomainException>(() => document.Delete(Client, Later));
            Assert.Equal(DocumentErrorCodes.InvalidState, error.Code);
            Assert.Null(document.DeletedAt);
        }
    }

    [Fact]
    public void A_deleted_document_is_not_deleted_again()
    {
        var document = InFinalState(DocumentStatus.Cancelled);
        document.Delete(Client, Later);

        Assert.Throws<InvalidOperationException>(() => document.Delete(Client, Later));
    }

    [Fact]
    public void Only_the_documents_client_deletes()
    {
        var document = InFinalState(DocumentStatus.Completed);

        Assert.Throws<ArgumentException>(() => document.Delete(OtherClient, Later));
        Assert.Throws<ArgumentException>(() => document.Delete(SupportPerson, Later));
        Assert.Null(document.DeletedAt);
    }
}
