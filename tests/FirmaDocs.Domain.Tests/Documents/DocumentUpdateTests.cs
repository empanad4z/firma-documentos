using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Documents.Events;
using static FirmaDocs.Domain.Tests.Documents.DocumentFactory;

namespace FirmaDocs.Domain.Tests.Documents;

// docs/estados.md, note 7: the client updates only the document's data, and not once it is finished.
public class DocumentUpdateTests
{
    private static readonly DateTimeOffset Later = Now.AddMinutes(5);

    private static readonly DocumentDetails NewDetails =
        new("Contrato indefinido", Description: null, "Contrato", """{"employeeId":"E-43"}""");

    public static TheoryData<string> OpenStates => ["received", "in progress", "failed"];

    [Theory]
    [MemberData(nameof(OpenStates))]
    public void A_document_not_finished_gets_new_data(string state)
    {
        var document = state switch
        {
            "received" => Receive(),
            "in progress" => Prepared(),
            _ => PreparationFailed(FailureReason.ProcessingError),
        };
        document.ClearEvents();
        var (status, version) = (document.Status, document.Version);

        document.Update(NewDetails, Client, Later);

        Assert.Equal(NewDetails.Title, document.Title);
        Assert.Null(document.Description);
        Assert.Equal(NewDetails.DocumentType, document.DocumentType);
        Assert.Equal(NewDetails.Metadata, document.Metadata);
        Assert.Equal(status, document.Status);
        Assert.Equal(version + 1, document.Version);
        Assert.Equal(Client, Assert.IsType<DocumentUpdated>(Assert.Single(document.Events)).Actor);
    }

    [Theory]
    [InlineData(DocumentStatus.Completed)]
    [InlineData(DocumentStatus.Rejected)]
    [InlineData(DocumentStatus.Cancelled)]
    [InlineData(DocumentStatus.Expired)]
    public void A_finished_document_keeps_its_data(DocumentStatus status)
    {
        var document = InFinalState(status);

        var error = Assert.Throws<DomainException>(() => document.Update(NewDetails, Client, Later));

        Assert.Equal(DocumentErrorCodes.InvalidState, error.Code);
        Assert.Equal("Contrato laboral", document.Title);
    }

    // Updating starts nothing new in the flow, so it does not compare with the expiration date.
    [Fact]
    public void A_document_past_its_date_is_updated_before_the_periodic_check()
    {
        var expiresAt = Now.AddHours(1);
        var document = Prepared(expiresAt: expiresAt);

        document.Update(NewDetails, Client, expiresAt.AddMinutes(1));

        Assert.Equal(NewDetails.Title, document.Title);
    }

    [Fact]
    public void The_title_is_still_required()
    {
        var document = Prepared();

        Assert.ThrowsAny<ArgumentException>(() => document.Update(NewDetails with { Title = " " }, Client, Later));
        Assert.ThrowsAny<ArgumentException>(
            () => document.Update(NewDetails with { Title = new string('a', Document.TitleMaxLength + 1) }, Client, Later));
    }

    [Fact]
    public void Only_the_documents_client_updates()
    {
        var document = Prepared();

        Assert.Throws<ArgumentException>(() => document.Update(NewDetails, OtherClient, Later));
        Assert.Equal("Contrato laboral", document.Title);
    }
}
